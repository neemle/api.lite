using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ValidationRules
{
    internal static IReadOnlyList<ValidationRule> Read(IPropertySymbol property, bool inherits) =>
        Read(property, inherits, ValidationKinds.All);

    internal static IReadOnlyList<ValidationRule> Read(
        IPropertySymbol property, bool inherits, IReadOnlyList<ValidationKind> kinds, IAssemblySymbol? from = null) =>
        Built(property, Applied(property, inherits, kinds), from);

    // The rules a validator is written with. An attribute that holds a value no generator can read makes none, so
    // that no default is written where the value should stand; reading and reporting it stay as they are.
    internal static IReadOnlyList<ValidationRule> Emitted(
        IPropertySymbol property, IReadOnlyList<ValidationKind> kinds, IAssemblySymbol from) =>
        Built(property, Applied(property, true, kinds).Where(x => !UnreadArguments.Any(x.Attribute)), from);

    private static IReadOnlyList<ValidationRule> Built(
        IPropertySymbol property,
        IEnumerable<(ValidationKind Kind, AttributeData Attribute, IPropertySymbol Declared)> attributes,
        IAssemblySymbol? from) =>
        SizedFirst([.. attributes
            .Select(applied => (applied.Kind, Site: Site(applied, property.Type, from)))
            .Where(read => Usable(read.Kind, read.Site))
            .Select(read => read.Kind.Rule(property, read.Site))]);

    // What the [ApiParam] constraints of a route or query parameter are as rules (APIL-124, OQ-017): [ApiParam] is
    // sugar for the model the body attributes make, so the default text and the code of each come from the registry.
    // The order is the order they are checked in. Format and Single have no rule kind, and ValuesFrom and NumbersFrom
    // give none.
    internal static IEnumerable<ValidationRule> FromApiParam(string name, ApiParamDoc doc)
    {
        if (!doc.Values.IsDefaultOrEmpty) yield return Sugar(ValidationKinds.OneOf, name, doc.Values);
        if (doc.MinLength is { } shortest) yield return Sugar(ValidationKinds.MinLength, name, [Length(shortest)]);
        if (doc.MaxLength is { } longest) yield return Sugar(ValidationKinds.MaxLength, name, [Length(longest)]);
        if (doc.Minimum is { } lowest) yield return Sugar(ValidationKinds.Minimum, name, Number(lowest));
        if (doc.Maximum is { } highest) yield return Sugar(ValidationKinds.Maximum, name, Number(highest));
    }

    // A parameter has no property: its name is the member and the wire name alike.
    private static ValidationRule Sugar(ValidationKind kind, string name, EquatableArray<string> args) =>
        new(kind.Kind, name, name, args, kind.Template, kind.Code);

    private static string Length(int bound) => bound.ToString(CultureInfo.InvariantCulture);

    // The layout of NumericBounds for a (double) bound compared as a double, the bound inclusive.
    private static EquatableArray<string> Number(double bound)
    {
        var text = EndpointEmit.Digits(bound);
        return [NumericBounds.ShapeDouble, "", text + "D", text, ""];
    }

    private static ValidationRule[] SizedFirst(ValidationRule[] rules)
    {
        var at = System.Array.FindIndex(rules, rule => rule.OfElements);
        if (at < 0) return rules;
        var later = rules.Skip(at + 1).ToArray();
        return
        [
            .. rules.Take(at),
            .. later.Where(IsSize),
            rules[at],
            .. later.Where(rule => !IsSize(rule)),
        ];
    }

    private static bool IsSize(ValidationRule rule) => ValidationKinds.IsSizeKind(rule.Kind);

    internal static ValidationSite Site(
        (ValidationKind Kind, AttributeData Attribute, IPropertySymbol Declared) applied, ITypeSymbol type,
        IAssemblySymbol? from) =>
        new(applied.Declared, applied.Kind.ValueTypeOf(type), applied.Attribute,
            from ?? applied.Declared.ContainingAssembly);

    private static bool Usable(ValidationKind kind, ValidationSite site) =>
        ValidationTexts.Check(kind, site.Attribute) is null && (kind.ReportOnly || kind.Problem(site) is null);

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
