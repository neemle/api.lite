using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Applied = (Neemle.ApiLite.Generator.ValidationKind Kind, Microsoft.CodeAnalysis.AttributeData Attribute,
    Microsoft.CodeAnalysis.IPropertySymbol Declared);

namespace Neemle.ApiLite.Generator;

public sealed partial class ValidationGenerator
{
    internal static readonly DiagnosticDescriptor TemplateOrCodeInvalid = new(
        "APILITE041", "A validation attribute has an ErrorMessage template or a Code that is not valid",
        "The [{0}] on '{1}' has an invalid {2}: {3}. The rule is not emitted. A text holds only the placeholders "
        + "its attribute takes and is not blank, a brace written twice is a literal brace, and a Code starts with a "
        + "letter and holds letters, digits, '_', '.' and '-'.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor TypeNotTaken = new(
        "APILITE042", "A validation attribute is on a member of a type it does not take",
        "The [{0}] on '{1}' cannot check a member of type '{2}': it takes {3}. The rule is not emitted. {4}.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private const string TypeAdvice = "Give the member a type the attribute takes, or remove the attribute";

    private const string ArgumentAdvice = "Change what the attribute is written with, or remove the attribute";

    internal static readonly DiagnosticDescriptor AttributeOnParameter = new(
        "APILITE049", "A validation attribute is on a primary-constructor parameter, where nothing reads it",
        "The [{0}] on parameter '{1}' of '{2}' checks nothing: the validator reads the attributes of properties only. "
        + "On a record, write [property: {0}(...)]; on a class or a struct, put the attribute on a property.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static List<ParameterRule> OnParameters(INamedTypeSymbol t, IReadOnlyList<ValidationKind> kinds) =>
        [.. PrimaryParameters(t).SelectMany(parameter => parameter.GetAttributes()
            .Where(attribute => kinds.Any(kind => kind.MetadataName == attribute.ClassName()))
            .Select(attribute => new ParameterRule(
                AttributeName(attribute), parameter.Name,
                t.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                Place.Of(attribute.ApplicationSyntaxReference))))];

    private static IEnumerable<IParameterSymbol> PrimaryParameters(INamedTypeSymbol t) => t.InstanceConstructors
        .Where(constructor => constructor.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is TypeDeclarationSyntax))
        .SelectMany(constructor => constructor.Parameters);

    private static void ReportParameters(SourceProductionContext spc, IEnumerable<ParameterRule> parameters)
    {
        foreach (var rule in parameters)
            spc.ReportDiagnostic(Diagnostic.Create(
                AttributeOnParameter, rule.Place.Where(), rule.Attribute, rule.Parameter, rule.Type));
    }

    private static List<BadTemplate> BadTemplates(
        INamedTypeSymbol t, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds) =>
        [.. Scan(
            t, assembly, kinds, ValidationRules.Applied,
            (kind, declared) => kind.Takes(declared.OriginalDefinition.Type), Bad)
            .OfType<BadTemplate>().Distinct()];

    // The attributes of a strict kind on a member of a type it does not take (APILITE042), found the way a bad text is.
    // A refusal is reported where it is declared when the declaration itself is refused: its type is not taken and
    // holds no type parameter. A declaration whose type is taken, though an override of it is not (a covariant return),
    // and one that holds a type parameter, which is judged at the closed type, are reported at the type that inherits.
    internal static List<RefusedRule> Refusals(
        INamedTypeSymbol t, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds) =>
        [.. Scan(
            t, assembly, kinds, ValidationRules.Refused,
            (kind, declared) => !kind.Takes(declared.OriginalDefinition.Type)
                && !ValidationRules.ContainsTypeParameter(declared.OriginalDefinition.Type), Refused)
            .Concat(Scan(
                    t, assembly, kinds, ValidationRules.Applied,
                    (kind, declared) => !ValidationRules.ContainsTypeParameter(declared.OriginalDefinition.Type),
                    BoundRefused)
                .OfType<RefusedRule>())
            .Concat(Scan(
                    t, assembly, kinds, ValidationRules.Applied,
                    (kind, declared) => PairReportedWhere(declared), PairRefused)
                .OfType<RefusedRule>())
            .Distinct()];

    // An attribute of a kind that takes the member's type but not the bound it was written with (APIL-95, AC9): reported
    // as a type that is not taken is, the reason where the accepted types are.
    private static RefusedRule? BoundRefused(Applied applied, IPropertySymbol property, string member, Place place) =>
        applied.Kind.BoundProblem?.Invoke(property.Type, applied.Attribute) is { } why
            ? new RefusedRule(
                AttributeName(applied.Attribute), member,
                property.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), why, place)
            {
                OfArguments = true,
            }
            : null;

    // A [Maximum] that no number can meet with a [Minimum] of the same member (APIL-97): the minimum is above it, or equal
    // to it with either exclusive. The pair is the attributes of the effective member, so a [Minimum] on a virtual member
    // and a [Maximum] on its override are one pair; it is reported once, at the [Maximum] (as a bound is, where it is
    // declared, or at the type that inherits it when the declaring type does not report it itself, PairReportedWhere).
    private static RefusedRule? PairRefused(Applied applied, IPropertySymbol property, string member, Place place) =>
        PairProblem(applied, property) is { } why
            ? new RefusedRule(
                AttributeName(applied.Attribute), member,
                property.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), why, place)
            {
                OfArguments = true,
            }
            : null;

    // Why the [Maximum] contradicts a [Minimum] of the property, or null. A bound that has a problem of its own is already
    // reported (BoundRefused) and is no part of a pair: a bound is never reported twice.
    private static string? PairProblem(Applied maximum, IPropertySymbol property) =>
        maximum.Kind == ValidationKinds.Maximum
        && ValidationKinds.Maximum.BoundProblem!(property.Type, maximum.Attribute) is null
            ? ValidationRules.Applied(property, true, [ValidationKinds.Minimum])
                .Where(minimum => ValidationKinds.Minimum.BoundProblem!(property.Type, minimum.Attribute) is null)
                .Select(minimum => NumericBounds.Contradiction(property.Type, minimum.Attribute, maximum.Attribute))
                .FirstOrDefault(why => why is not null)
            : null;

    // Whether the declaration itself reports a pair: a property of a type in this compilation, with a [Maximum] of its own
    // that contradicts a [Minimum] it has or inherits, and no type parameter (judged at the closed type that inherits it).
    private static bool PairReportedWhere(IPropertySymbol declared) =>
        !ValidationRules.ContainsTypeParameter(declared.OriginalDefinition.Type)
        && ValidationRules.Applied(declared, false, [ValidationKinds.Maximum])
            .Any(maximum => PairProblem(maximum, declared) is not null);

    // One finding for each attribute `read` picks, at the place it is reported. A property the type declares is read
    // with its own attributes and reported at the attribute. A property read with the attributes it overrides is
    // reported where the attribute is declared when `declaredHere` says the declaration itself has the finding (the
    // declaring type is in this compilation's source, so that type's own scan reports it), and else once at the type
    // that inherits it, which names the base member.
    private static IEnumerable<TFinding> Scan<TFinding>(
        INamedTypeSymbol t, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds,
        Func<IPropertySymbol, bool, IReadOnlyList<ValidationKind>, IEnumerable<Applied>> read,
        Func<ValidationKind, IPropertySymbol, bool> declaredHere,
        Func<Applied, IPropertySymbol, string, Place, TFinding> make)
    {
        var own = t.GetMembers().OfType<IPropertySymbol>().SelectMany(property => read(property, false, kinds)
            .Select(applied => make(
                applied, property, applied.Declared.Name, Place.Of(applied.Attribute.ApplicationSyntaxReference))));
        var place = Place.Of(t.Locations.FirstOrDefault(location => location.IsInSource));
        var inherited = RuleProperties(t).SelectMany(property => read(property, true, kinds)
            .Where(applied => !ReportedWhereDeclared(applied, assembly, declaredHere))
            .Select(applied => make(applied, property, Member(applied.Declared), place)));
        return own.Concat(inherited);
    }

    private static BadTemplate? Bad(Applied applied, IPropertySymbol property, string member, Place place) =>
        ValidationTexts.Check(applied.Kind, applied.Attribute) is { } problem
            ? new BadTemplate(AttributeName(applied.Attribute), member, problem, place)
            : null;

    private static RefusedRule Refused(Applied applied, IPropertySymbol property, string member, Place place) =>
        new(AttributeName(applied.Attribute), member,
            property.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            applied.Kind.AcceptedTypes, place);

    private static string AttributeName(AttributeData attribute) =>
        attribute.AttributeClass!.Name.Replace("Attribute", "");

    private static bool ReportedWhereDeclared(
        Applied applied, IAssemblySymbol assembly, Func<ValidationKind, IPropertySymbol, bool> declaredHere) =>
        InSource(applied.Declared.ContainingType.OriginalDefinition, assembly)
        && declaredHere(applied.Kind, applied.Declared);

    private static string Member(IPropertySymbol declared) =>
        declared.ContainingType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) + "." + declared.Name;

    private static void ReportBadTemplates(SourceProductionContext spc, IEnumerable<BadTemplate> bad)
    {
        foreach (var template in bad)
            spc.ReportDiagnostic(Diagnostic.Create(
                TemplateOrCodeInvalid, template.Place.Where(), template.Attribute, template.Property,
                template.Problem.Part, template.Problem.Why));
    }

    internal static Diagnostic Describe(RefusedRule refused) => Diagnostic.Create(
        TypeNotTaken, refused.Place.Where(), refused.Attribute, refused.Property, refused.Type, refused.Accepted,
        refused.OfArguments ? ArgumentAdvice : TypeAdvice);

    private static void ReportRefusals(SourceProductionContext spc, IEnumerable<RefusedRule> refused)
    {
        foreach (var rule in refused) spc.ReportDiagnostic(Describe(rule));
    }

    internal sealed record RefusedRule(string Attribute, string Property, string Type, string Accepted, Place Place)
    {
        internal bool OfArguments { get; init; }
    }

    internal sealed record ParameterRule(string Attribute, string Parameter, string Type, Place Place);

    internal sealed record BadTemplate(string Attribute, string Property, TextProblem Problem, Place Place);

    internal sealed record Place(
        string Path, int Start, int Length, int StartLine, int StartColumn, int EndLine, int EndColumn)
    {
        internal static Place Of(SyntaxReference? reference) =>
            Of(reference is null ? null : reference.SyntaxTree.GetLocation(reference.Span));

        internal static Place Of(Location? location)
        {
            if (location is not { IsInSource: true }) return new Place("", 0, 0, 0, 0, 0, 0);
            var span = location.GetLineSpan().Span;
            return new Place(
                location.SourceTree!.FilePath, location.SourceSpan.Start, location.SourceSpan.Length,
                span.Start.Line, span.Start.Character, span.End.Line, span.End.Character);
        }

        internal Location Where() => Length == 0
            ? Location.None
            : Location.Create(
                Path, new TextSpan(Start, Length),
                new LinePositionSpan(new LinePosition(StartLine, StartColumn), new LinePosition(EndLine, EndColumn)));
    }
}
