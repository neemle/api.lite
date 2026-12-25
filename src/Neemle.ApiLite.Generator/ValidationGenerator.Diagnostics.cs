using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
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
        "The [{0}] on '{1}' cannot check a member of type '{2}': it takes {3}. {4}.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor PatternRefused = new(
        "APILITE043", "A [Pattern] holds a pattern the validator cannot use",
        "The [{0}] on '{1}' holds a pattern the validator cannot use ({2}). The rule is not emitted. A pattern is "
        + "not empty, holds at most " + PatternCheck.MaxLength + " characters and is one the .NET NonBacktracking "
        + "engine builds.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor CheckRefused = new(
        "APILITE044", "A [Check] names a method that cannot be resolved",
        "The [{0}] on '{1}' names a method that cannot be resolved for a call. {2} The rule is not emitted.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor NestedCycle = new(
        "APILITE045", "A [Valid] member is on a cycle of nested objects",
        "The [Valid] on '{0}' is on a cycle of nested objects ({1}), so the generated validator does not follow it. "
        + "Remove [Valid] on a member of the cycle and check that value in the action, or break the cycle.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static void ReportCycles(
        SourceProductionContext spc, ValidatedType[] models, (string TypeFull, ValidationRule[] Rules)[] types)
    {
        var written = models.SelectMany(model => model.Valids
                .Select(valid => (Key: (model.TypeFull, valid.Member), valid.At)))
            .ToLookup(valid => valid.Key, valid => valid.At);
        foreach (var (holder, rule, path) in ValidCycles.Find(types))
            spc.ReportDiagnostic(Diagnostic.Create(
                NestedCycle, written[(holder, rule.Member)].First().Where(), holder + "." + rule.Member, path));
    }

    private const string TypeAdvice = "Give the member a type the attribute takes, or remove the attribute";

    private const string ArgumentAdvice = "Change what the attribute is written with, or remove the attribute";

    private const string Omitted = "The rule is not emitted. ";

    private static List<BadTemplate> BadTemplates(
        INamedTypeSymbol t, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds) =>
        [.. Scan(
            t, assembly, kinds, ValidationRules.Applied,
            applied => applied.Kind.Takes(applied.Declared.OriginalDefinition.Type)
                && (applied.Kind != ValidationKinds.RequiredItems
                    || ValidationRules.IsSized(applied.Declared.OriginalDefinition)),
            Bad)
            .OfType<BadTemplate>().Distinct()];

    // The attributes of a strict kind on a member of a type it does not take (APILITE042), found the way a bad text is.
    // A refusal is reported where it is declared when the declaration itself is refused: its type is not taken and
    // holds no type parameter. A declaration whose type is taken, though an override of it is not (a covariant return),
    // and one that holds a type parameter, which is judged at the closed type, are reported at the type that inherits.
    internal static List<RefusedRule> Refusals(
        INamedTypeSymbol t, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds) =>
        [.. Scan(
            t, assembly, kinds, ValidationRules.Refused,
            applied => !applied.Kind.Takes(applied.Declared.OriginalDefinition.Type)
                && !ValidationRules.ContainsTypeParameter(applied.Declared.OriginalDefinition.Type), Refused)
            .Concat(Scan(
                    t, assembly, kinds, ValidationRules.Judged,
                    applied => JudgedWhereDeclared(applied, assembly),
                    (applied, property, member, place) => BoundRefused(applied, property, member, place, assembly))
                .OfType<RefusedRule>())
            .Concat(Scan(
                    t, assembly, kinds, ValidationRules.Applied,
                    applied => PairReportedWhere(applied.Declared), PairRefused)
                .OfType<RefusedRule>())
            .Distinct()];

    // An attribute of a kind that takes the member's type but not the bound it was written with (APIL-95, AC9): reported
    // as a type that is not taken is, the reason where the accepted types are.
    private static bool JudgedWhereDeclared(Applied applied, IAssemblySymbol assembly)
    {
        var type = applied.Declared.OriginalDefinition.Type;
        if (applied.Kind == ValidationKinds.Check)
            return !ValidationRules.ContainsTypeParameter(type)
                || applied.Kind.Problem(ValidationRules.Site(applied, type, assembly)) is not null;
        return applied.Kind == ValidationKinds.Pattern || applied.Kind.Takes(type)
            || !ValidationRules.ContainsTypeParameter(type);
    }

    private static RefusedRule? BoundRefused(
        Applied applied, IPropertySymbol property, string member, Place place, IAssemblySymbol assembly) =>
        applied.Kind.Problem(ValidationRules.Site(applied, property.Type, assembly)) is { } why
            ? new RefusedRule(
                AttributeName(applied.Attribute), member,
                property.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), why, place)
            {
                OfArguments = true,
                OfPattern = applied.Kind == ValidationKinds.Pattern,
                OfCheck = applied.Kind == ValidationKinds.Check,
                OfValid = applied.Kind == ValidationKinds.Valid,
                Written = applied.Kind.ReportOnly,
            }
            : null;

    private static RefusedRule? PairRefused(Applied applied, IPropertySymbol property, string member, Place place) =>
        PairProblem(applied, property) is { } why
            ? new RefusedRule(
                AttributeName(applied.Attribute), member,
                property.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), why, place)
            {
                OfArguments = true,
                Written = true,
            }
            : null;

    private static string? PairProblem(Applied upper, IPropertySymbol property) =>
        upper.Kind.Pair is { Lower: var lower, Contradiction: var contradiction }
        && upper.Kind.BoundProblem!(property.Type, upper.Attribute) is null
            ? ValidationRules.Applied(property, true, [lower])
                .Where(found => lower.BoundProblem!(property.Type, found.Attribute) is null)
                .Select(found => contradiction(property.Type, found.Attribute, upper.Attribute))
                .FirstOrDefault(why => why is not null)
            : null;

    private static bool PairReportedWhere(IPropertySymbol declared) =>
        ValidationRules.Applied(declared.OriginalDefinition, false, ValidationKinds.Paired)
            .Any(upper => PairProblem(upper, declared.OriginalDefinition) is not null);

    // One finding for each attribute `read` picks, at the place it is reported. A property the type declares is read
    // with its own attributes and reported at the attribute. A property read with the attributes it overrides is
    // reported where the attribute is declared when `declaredHere` says the declaration itself has the finding (the
    // declaring type is in this compilation's source, so that type's own scan reports it), and else once at the type
    // that inherits it, which names the base member.
    private static IEnumerable<TFinding> Scan<TFinding>(
        INamedTypeSymbol t, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds,
        Func<IPropertySymbol, bool, IReadOnlyList<ValidationKind>, IEnumerable<Applied>> read,
        Func<Applied, bool> declaredHere,
        Func<Applied, IPropertySymbol, string, Place, TFinding> make)
    {
        var own = t.GetMembers().OfType<IPropertySymbol>().SelectMany(property => read(property, false, kinds)
            .Select(applied => make(
                applied, property, applied.Declared.Name, Place.Of(applied.Attribute.ApplicationSyntaxReference))));
        var place = Place.Of(t.Locations.FirstOrDefault(location => location.IsInSource));
        var inherited = RuleProperties(t).SelectMany(property => read(property, true, kinds)
            .Where(applied => !ReportedWhereDeclared(applied, assembly, declaredHere)
                && !ReportedByTheBase(applied, property, t, assembly, kinds))
            .Select(applied => ActivatedBelow(applied, assembly)
                ? make(applied, property, Member(applied.Declared.OriginalDefinition), Written(applied.Attribute))
                : make(applied, property, Member(applied.Declared), place)));
        return own.Concat(inherited);
    }

    private static bool ReportedByTheBase(
        Applied applied, IPropertySymbol property, INamedTypeSymbol t, IAssemblySymbol assembly,
        IReadOnlyList<ValidationKind> kinds) =>
        InSource(applied.Declared.ContainingType.OriginalDefinition, assembly)
        && Above(property, t, kinds) is { } above
        && !ValidationRules.ContainsTypeParameter(above.OriginalDefinition.Type)
        && InSource(above.ContainingType.OriginalDefinition, assembly);

    private static IPropertySymbol? Above(
        IPropertySymbol property, INamedTypeSymbol t, IReadOnlyList<ValidationKind> kinds) =>
        !SymbolEqualityComparer.Default.Equals(property.ContainingType, t) ? property
        : ValidationRules.States(property, kinds)
            || !SymbolEqualityComparer.Default.Equals(property.Type, property.OverriddenProperty!.Type) ? null
        : property.OverriddenProperty;

    private static Place Written(AttributeData attribute) => Place.Of(attribute.ApplicationSyntaxReference);

    private static bool ActivatedBelow(Applied applied, IAssemblySymbol assembly) =>
        applied.Kind == ValidationKinds.RequiredItems
        && InSource(applied.Declared.ContainingType.OriginalDefinition, assembly);

    private static BadTemplate? Bad(Applied applied, IPropertySymbol property, string member, Place place) =>
        ValidationTexts.Check(applied.Kind, applied.Attribute) is { } problem
            ? new BadTemplate(AttributeName(applied.Attribute), member, problem, place)
            : null;

    private static RefusedRule Refused(Applied applied, IPropertySymbol property, string member, Place place) =>
        new(AttributeName(applied.Attribute), member,
            property.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            applied.Kind.AcceptedTypes, place);

    private static string AttributeName(AttributeData attribute) => AttributeName(attribute.AttributeClass!);

    internal static string AttributeName(INamedTypeSymbol attribute) => attribute.Name.Replace("Attribute", "");

    private static bool ReportedWhereDeclared(
        Applied applied, IAssemblySymbol assembly, Func<Applied, bool> declaredHere) =>
        InSource(applied.Declared.ContainingType.OriginalDefinition, assembly) && declaredHere(applied);

    private static string Member(IPropertySymbol declared) =>
        declared.ContainingType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) + "." + declared.Name;

    private static void ReportBadTemplates(SourceProductionContext spc, IEnumerable<BadTemplate> bad)
    {
        foreach (var template in bad)
            spc.ReportDiagnostic(Diagnostic.Create(
                TemplateOrCodeInvalid, template.Place.Where(), template.Attribute, template.Property,
                template.Problem.Part, template.Problem.Why));
    }

    internal static Diagnostic Describe(RefusedRule refused) => refused.OfCheck
        ? Diagnostic.Create(
            CheckRefused, refused.Place.Where(), refused.Attribute, refused.Property, refused.Accepted)
        : refused.OfPattern
        ? Diagnostic.Create(
            PatternRefused, refused.Place.Where(), refused.Attribute, refused.Property, refused.Accepted)
        : Diagnostic.Create(
            TypeNotTaken, refused.Place.Where(), refused.Attribute, refused.Property, refused.Type, refused.Accepted,
            Advice(refused));

    private static string Advice(RefusedRule refused) =>
        (refused.Written ? "" : Omitted)
        + (refused.OfValid ? ValidTargets.Remedy : refused.OfArguments ? ArgumentAdvice : TypeAdvice);

    private static void ReportRefusals(SourceProductionContext spc, IEnumerable<RefusedRule> refused)
    {
        foreach (var rule in refused) spc.ReportDiagnostic(Describe(rule));
    }

    internal sealed record RefusedRule(string Attribute, string Property, string Type, string Accepted, Place Place)
    {
        internal bool OfArguments { get; init; }

        internal bool OfPattern { get; init; }

        internal bool OfCheck { get; init; }

        internal bool OfValid { get; init; }

        internal bool Written { get; init; }
    }

    internal sealed record ParameterRule(
        string Attribute, string Parameter, string Type, string Advice, Place Place);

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
