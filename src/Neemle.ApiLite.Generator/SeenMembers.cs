using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// The members the ApiLite generators saw on a type, and the keys a manifest of them is carried under. ONE predicate:
// the manifest generator that writes the list and the analyzer that diffs the final symbols against it both call
// Members, so a member one of them counts is a member the other counts. Members lists the OWN declared properties of a
// type definition (the body graph holds every source base type as its own entry, so a base member is listed once, at
// its declaring type) that the JSON codec of this package writes: public, instance, no index parameter, a public
// getter, and not skipped by the ignore names. A member that is skipped only under a condition (WhenWritingNull and
// the other conditional values) stays on the wire and stays in the list. Over-inclusion is the safe direction for a
// member that is hidden or overridden; the test over the emitted codec pins every difference.
internal static class SeenMembers
{
    internal const string Prefix = "Neemle.ApiLite.SeenMembers.v1:";

    // The manifest entry that carries the effective ignore names the lists were made with.
    internal const string IgnoreKey = Prefix + "#ignore";

    // The metadata name keeps its arity (Payload`1) and writes a nested type as Outer+Inner, as a compilation
    // resolves it.
    internal static string Key(INamedTypeSymbol type) => Prefix + SymbolNames.MetadataName(type);

    // The prefix of the entries that carry the base type a manifest type had when the generators read it, one per type
    // beside the member list under Key: a peer can give a type a base (a partial declaration with a base list), which
    // adds the base's properties to its wire shape without adding an own property name. The entries have a prefix of
    // their own, so a reader of the member lists (Prefix) sees exactly the entries it always saw.
    internal const string BasePrefix = "Neemle.ApiLite.SeenBases.v1:";

    internal static string BaseKey(INamedTypeSymbol type) => BasePrefix + SymbolNames.MetadataName(type);

    // The metadata name of the type's base definition, empty for none (System.Object, System.ValueType, an interface).
    internal static string BaseOf(INamedTypeSymbol type) =>
        type.BaseType is { SpecialType: not (SpecialType.System_Object or SpecialType.System_ValueType) } baseType
            ? SymbolNames.MetadataName(baseType.OriginalDefinition)
            : "";

    internal static ImmutableArray<string> Members(INamedTypeSymbol type, ImmutableArray<string> ignoreNames) =>
        Members(type, ignoreNames, new SeenMembersCache());

    // The same with the memory of a caller that asks for many types: an attribute class's name and an enum's field
    // by value are worked out once for the whole run and not once per property.
    internal static ImmutableArray<string> Members(
        INamedTypeSymbol type, ImmutableArray<string> ignoreNames, SeenMembersCache cache) =>
        [.. WireMembers.Written(type, ignoreNames, cache).Select(p => p.Name).Order(StringComparer.Ordinal)];
}
