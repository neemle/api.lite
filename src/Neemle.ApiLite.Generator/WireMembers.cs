using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// The rules that say which properties of a type are on the JSON wire and which of them an ignore attribute takes off
// it, in ONE place: the manifest of seen members (SeenMembers), the reach of the body graph (BodyGraph) and the
// schema of an [McpEnvelope] (McpEnvelopeSchema) all ask here, so a member one of them counts is a member the others
// count, and the codec's own plan (json.lite's Planner) is the rule they follow.
internal static class WireMembers
{
    // A property the codec can consider: an instance property with no index parameter and public. This is the widest
    // set (the body graph reads it whatever the property's accessors or attributes say: it may hold more than the
    // codec writes, never less).
    internal static bool IsCandidate(IPropertySymbol property) =>
        property is { IsStatic: false, IsIndexer: false, DeclaredAccessibility: Accessibility.Public }
        && property.Parameters.Length == 0;

    // A candidate the codec can WRITE: it has a public getter.
    internal static bool IsReadable(IPropertySymbol property) =>
        IsCandidate(property) && property.GetMethod is { DeclaredAccessibility: Accessibility.Public };

    // The first attribute of the first name in list order that any attribute of the property matches, the class matched
    // by the name the codec spells it with (SeenMembersCache.NameOf), never by its display name. An attribute's name is
    // worked out the first time a name is compared with it, and not at all for one the search never reaches.
    internal static AttributeData? First(
        IPropertySymbol property, ImmutableArray<string> names, SeenMembersCache cache)
    {
        if (names.IsDefaultOrEmpty) return null;
        var attributes = property.GetAttributes();
        if (attributes.IsEmpty) return null;
        var spelt = new string?[attributes.Length];
        foreach (var name in names)
            for (var i = 0; i < attributes.Length; i++)
                if ((spelt[i] ??= cache.NameOf(attributes[i])) == name) return attributes[i];
        return null;
    }

    // What the first matching ignore attribute makes of the property. The condition is the named argument Condition,
    // else a single enum constructor argument; none means Always. A condition that is an array is no enum value, and
    // one the codec does not know keeps the member, as the codec does.
    internal static IgnoreKind Ignore(
        IPropertySymbol property, ImmutableArray<string> names, SeenMembersCache cache)
    {
        if (First(property, names, cache) is not { } attribute) return IgnoreKind.None;
        var condition = attribute.NamedArguments.FirstOrDefault(a => a.Key == "Condition").Value;
        if (condition.Kind == TypedConstantKind.Array) return IgnoreKind.None;
        if ((condition.IsNull || condition.Value is null) && attribute.ConstructorArguments.Length == 1
            && attribute.ConstructorArguments[0].Kind == TypedConstantKind.Enum)
            condition = attribute.ConstructorArguments[0];
        if (condition.IsNull || condition.Value is null) return IgnoreKind.Always;
        return cache.KindOf(condition.Type!, condition.Value);
    }

    // The properties a type definition declares itself that the codec writes and no ignore attribute always drops.
    internal static IEnumerable<IPropertySymbol> Written(
        INamedTypeSymbol type, ImmutableArray<string> names, SeenMembersCache cache) =>
        type.OriginalDefinition.GetMembers().OfType<IPropertySymbol>()
            .Where(p => IsReadable(p) && Ignore(p, names, cache) != IgnoreKind.Always);
}
