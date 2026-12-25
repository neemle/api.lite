using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using static Neemle.ApiLite.Generator.ValidationGenerator;
using Applied = (Neemle.ApiLite.Generator.ValidationKind Kind, Microsoft.CodeAnalysis.AttributeData Attribute,
    Microsoft.CodeAnalysis.IPropertySymbol Declared);

namespace Neemle.ApiLite.Generator;

internal static class ValidationFindings
{
    internal static List<BadTemplate> BadTemplates(
        INamedTypeSymbol t, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds) =>
        [.. Scan(
            t, (assembly, kinds), ValidationRules.Applied,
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
            t, (assembly, kinds), ValidationRules.Refused,
            applied => !applied.Kind.Takes(applied.Declared.OriginalDefinition.Type)
                && !ValidationRules.ContainsTypeParameter(applied.Declared.OriginalDefinition.Type), Refused)
            .Concat(Scan(
                    t, (assembly, kinds), ValidationRules.Judged,
                    applied => JudgedWhereDeclared(applied, assembly),
                    (applied, property, member, place) => BoundRefused(applied, property, member, place, assembly))
                .OfType<RefusedRule>())
            .Concat(Scan(
                    t, (assembly, kinds), ValidationRules.Applied,
                    applied => PairReportedWhere(applied.Declared), PairRefused)
                .OfType<RefusedRule>())
            .Distinct()];

    // An attribute of a kind that takes the member's type but not the bound it was written with (APIL-95, AC9):
    // reported as a type that is not taken is, the reason where the accepted types are.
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
            ? Argued(applied, property, member, why, place) with
            {
                OfPattern = applied.Kind == ValidationKinds.Pattern,
                OfCheck = applied.Kind == ValidationKinds.Check,
                OfValid = applied.Kind == ValidationKinds.Valid,
                Written = applied.Kind.ReportOnly,
            }
            : null;

    private static RefusedRule? PairRefused(Applied applied, IPropertySymbol property, string member, Place place) =>
        PairProblem(applied, property) is { } why
            ? Argued(applied, property, member, why, place) with { Written = true }
            : null;

    private static RefusedRule Argued(
        Applied applied, IPropertySymbol property, string member, string why, Place place) =>
        Refusal(applied, property, member, why, place) with { OfArguments = true };

    private static RefusedRule Refusal(
        Applied applied, IPropertySymbol property, string member, string accepted, Place place) =>
        new(AttributeName(applied.Attribute), member,
            property.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), accepted, place);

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
        INamedTypeSymbol t, (IAssemblySymbol Assembly, IReadOnlyList<ValidationKind> Kinds) scope,
        Func<IPropertySymbol, bool, IReadOnlyList<ValidationKind>, IEnumerable<Applied>> read,
        Func<Applied, bool> declaredHere,
        Func<Applied, IPropertySymbol, string, Place, TFinding> make)
    {
        var own = t.GetMembers().OfType<IPropertySymbol>().SelectMany(property => read(property, false, scope.Kinds)
            .Select(applied => make(
                applied, property, applied.Declared.Name, Place.Of(applied.Attribute.ApplicationSyntaxReference))));
        var place = Place.OfType(t);
        var inherited = RuleProperties(t).SelectMany(property => read(property, true, scope.Kinds)
            .Where(applied => !ReportedWhereDeclared(applied, scope.Assembly, declaredHere)
                && !ReportedByTheBase(applied, property, t, scope.Assembly, scope.Kinds))
            .Select(applied => ActivatedBelow(applied, scope.Assembly)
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
        Refusal(applied, property, member, applied.Kind.AcceptedTypes, place);

    private static bool ReportedWhereDeclared(
        Applied applied, IAssemblySymbol assembly, Func<Applied, bool> declaredHere) =>
        InSource(applied.Declared.ContainingType.OriginalDefinition, assembly) && declaredHere(applied);

    internal static string Member(IPropertySymbol declared) =>
        declared.ContainingType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) + "." + declared.Name;
}
