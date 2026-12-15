using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ValidationRules
{
    internal static IReadOnlyList<ValidationRule> Read(IPropertySymbol property, bool inherits) =>
        Read(property, inherits, ValidationKinds.All);

    internal static IReadOnlyList<ValidationRule> Read(
        IPropertySymbol property, bool inherits, IReadOnlyList<ValidationKind> kinds) =>
        [.. Applied(property, inherits, kinds)
            .Where(applied => ValidationTexts.Check(applied.Kind, applied.Attribute) is null
                && !Unusable(applied.Kind, property, applied.Attribute))
            .Select(applied => applied.Kind.Rule(property, applied.Attribute))];

    private static bool Unusable(ValidationKind kind, IPropertySymbol property, AttributeData attribute) =>
        !kind.ReportOnly && kind.BoundProblem?.Invoke(property.Type, attribute) is not null;

    // The attributes of the registry on the property (and, when it inherits, on what it overrides) that the registry
    // reads on a member of the property's type.
    internal static IEnumerable<(ValidationKind Kind, AttributeData Attribute, IPropertySymbol Declared)> Applied(
        IPropertySymbol property, bool inherits, IReadOnlyList<ValidationKind> kinds) =>
        Matched(property, inherits, kinds).Where(matched => matched.Kind.Takes(property.Type));

    internal static IEnumerable<(ValidationKind Kind, AttributeData Attribute, IPropertySymbol Declared)> Judged(
        IPropertySymbol property, bool inherits, IReadOnlyList<ValidationKind> kinds) =>
        Matched(property, inherits, kinds).Where(matched => matched.Kind.Takes(property.Type)
            || (matched.Kind == ValidationKinds.Pattern && ContainsTypeParameter(property.Type)));

    internal static bool Declares(IPropertySymbol property, bool inherits, IReadOnlyList<ValidationKind> kinds) =>
        Declaring(property, inherits, kinds).Any();

    internal static IEnumerable<(ValidationKind Kind, AttributeData Attribute, IPropertySymbol Declared)> Declaring(
        IPropertySymbol property, bool inherits, IReadOnlyList<ValidationKind> kinds) =>
        Matched(property, inherits, kinds).Where(matched => matched.Kind.Strict || matched.Kind.Takes(property.Type));

    // The type gate: the attributes of a strict kind that does not take the property's type. Such an attribute makes no
    // rule and is reported (APILITE042); an attribute of a kind that is not strict on a type it does not take is no
    // rule and no report, as before. A member whose type holds a type parameter (T, T[], List<T>) is not judged: it has
    // no type yet, and is judged at the closed type that inherits it.
    internal static IEnumerable<(ValidationKind Kind, AttributeData Attribute, IPropertySymbol Declared)> Refused(
        IPropertySymbol property, bool inherits, IReadOnlyList<ValidationKind> kinds) =>
        Matched(property, inherits, kinds).Where(matched => matched.Kind.Strict && !matched.Kind.Takes(property.Type)
            && !ContainsTypeParameter(property.Type));

    // Whether the type is a type parameter or holds one, as an array element or at any depth of a type argument.
    internal static bool ContainsTypeParameter(ITypeSymbol type) =>
        type.TypeKind == TypeKind.TypeParameter
        || (type is IArrayTypeSymbol array && ContainsTypeParameter(array.ElementType))
        || (type is INamedTypeSymbol named && named.TypeArguments.Any(ContainsTypeParameter));

    private static IEnumerable<(ValidationKind Kind, AttributeData Attribute, IPropertySymbol Declared)> Matched(
        IPropertySymbol property, bool inherits, IReadOnlyList<ValidationKind> kinds)
    {
        foreach (var (declared, attribute) in Attributes(property, inherits))
            if (kinds.FirstOrDefault(kind => kind.MetadataName == attribute.ClassName()) is { } kind)
                yield return (Judging(kind, property), attribute, declared);
    }

    private static ValidationKind Judging(ValidationKind kind, IPropertySymbol property) =>
        kind.MetadataName != ValidationKinds.Required.MetadataName ? kind
        : IsSized(property) ? ValidationKinds.RequiredItems
        : ValidationKinds.Required;

    internal static bool States(IPropertySymbol property, IReadOnlyList<ValidationKind> kinds) =>
        property.GetAttributes().Any(attribute => kinds.Any(kind => kind.MetadataName == attribute.ClassName()));

    internal static bool IsSized(IPropertySymbol property) =>
        ItemCounts.Accepts(property.Type) && Attributes(property, true)
            .Any(found => ValidationKinds.IsSizeAttribute(found.Attribute.ClassName()));

    private static IEnumerable<(IPropertySymbol Declared, AttributeData Attribute)> Attributes(
        IPropertySymbol property, bool inherits)
    {
        foreach (var attribute in property.GetAttributes()) yield return (property, attribute);
        for (var overridden = property.OverriddenProperty; inherits && overridden is not null;
            overridden = overridden.OverriddenProperty)
            foreach (var attribute in overridden.GetAttributes()) yield return (overridden, attribute);
    }
}
