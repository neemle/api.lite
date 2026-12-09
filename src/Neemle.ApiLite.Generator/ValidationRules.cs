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
            .Where(applied => ValidationTexts.Check(applied.Kind, applied.Attribute) is null)
            .Select(applied => applied.Kind.Rule(property, applied.Attribute))];

    internal static IEnumerable<(ValidationKind Kind, AttributeData Attribute)> Applied(
        IPropertySymbol property, bool inherits, IReadOnlyList<ValidationKind> kinds)
    {
        foreach (var attribute in Attributes(property, inherits))
            if (kinds.FirstOrDefault(kind => kind.MetadataName == attribute.ClassName()) is { } kind
                && kind.Accepts(property.Type))
                yield return (kind, attribute);
    }

    private static IEnumerable<AttributeData> Attributes(IPropertySymbol property, bool inherits)
    {
        var attributes = property.GetAttributes().AsEnumerable();
        for (var overridden = property.OverriddenProperty; inherits && overridden is not null;
            overridden = overridden.OverriddenProperty)
            attributes = attributes.Concat(overridden.GetAttributes());
        return attributes;
    }
}
