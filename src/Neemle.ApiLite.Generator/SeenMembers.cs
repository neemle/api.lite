using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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
    internal static string Key(INamedTypeSymbol type) => Prefix + BodyGraph.MetadataName(type);

    internal static ImmutableArray<string> Members(INamedTypeSymbol type, ImmutableArray<string> ignoreNames) =>
        Members(type, ignoreNames, new SeenMembersCache());

    // The same with the memory of a caller that asks for many types: an attribute class's name and an enum's field
    // by value are worked out once for the whole run and not once per property.
    internal static ImmutableArray<string> Members(
        INamedTypeSymbol type, ImmutableArray<string> ignoreNames, SeenMembersCache cache) =>
        [.. type.OriginalDefinition.GetMembers().OfType<IPropertySymbol>()
            .Where(p => !p.IsStatic
                && p.Parameters.Length == 0
                && p.DeclaredAccessibility == Accessibility.Public
                && p.GetMethod is { DeclaredAccessibility: Accessibility.Public }
                && !Skipped(p, ignoreNames, cache))
            .Select(p => p.Name)
            .Order(StringComparer.Ordinal)];

    // json.lite's Planner.Ignore, which treats a configured ignore name like a built-in one: the first attribute of the
    // first name in list order that any attribute of the property matches decides, the class matched by its metadata
    // name (Ns.Outer+Nested), never by its display name. The condition is the named argument Condition, else a single
    // enum constructor argument; none means Always. The enum FIELD whose value it is decides: only Always skips the
    // member, so Never, WhenWritingNull, WhenWritingDefault and a value json.lite does not know keep it on the wire.
    private static bool Skipped(IPropertySymbol property, ImmutableArray<string> ignoreNames, SeenMembersCache cache)
    {
        if (ignoreNames.IsDefaultOrEmpty) return false;
        var attributes = property.GetAttributes();
        if (attributes.IsEmpty) return false;
        // An attribute's name comes from the cache the first time a name is compared with it (not built at all for an
        // attribute the search never reaches); the first name in list order that matches decides.
        var names = new string?[attributes.Length];
        foreach (var name in ignoreNames)
            for (var i = 0; i < names.Length; i++)
                if ((names[i] ??= cache.NameOf(attributes[i])) == name)
                    return Always(attributes[i], cache);
        return false;
    }

    private static bool Always(AttributeData attribute, SeenMembersCache cache)
    {
        var condition = attribute.NamedArguments.FirstOrDefault(a => a.Key == "Condition").Value;
        // A Condition that is an array is no enum value (reading its Value throws): the member stays listed.
        if (condition.Kind == TypedConstantKind.Array) return false;
        if ((condition.IsNull || condition.Value is null) && attribute.ConstructorArguments.Length == 1
            && attribute.ConstructorArguments[0].Kind == TypedConstantKind.Enum)
            condition = attribute.ConstructorArguments[0];
        if (condition.IsNull || condition.Value is null) return true;
        return cache.IsAlways(condition.Type!, condition.Value);
    }
}

// What the predicate works out per symbol and would otherwise repeat per property: the metadata name of an attribute
// class (the one place such a name is made for the ignore match) and, per condition type, the one constant value that
// means Always. A caller owns one and passes it to every Members call of a run (a generator pass, a compilation); it
// holds symbols, so it is never static and never outlives the run. Both maps fill on first use; a concurrent analyzer
// may share one. Nothing here is keyed by a value the source supplies: a constant is compared, never hashed.
internal sealed class SeenMembersCache
{
    private readonly ConcurrentDictionary<INamedTypeSymbol, string> names = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<ITypeSymbol, AlwaysValue> always = new(SymbolEqualityComparer.Default);

    // The metadata name of an attribute's class, null for a class that does not resolve (it matches no name). A
    // constructed generic (Hide<A>, Hide<B>) has the name of its definition, so the definition is the key.
    internal string? NameOf(AttributeData attribute) =>
        attribute.AttributeClass is { TypeKind: not TypeKind.Error } type
            ? names.GetOrAdd(type.OriginalDefinition, static t => Spelled(t))
            : null;

    // The name json.lite compares a configured attribute name with: Planner.MetadataName (src/Emit/Planner.cs), which
    // writes the namespace with ToDisplayString, so a namespace whose name is a keyword is spelt as C# spells it
    // (@event.HideAttribute), unlike BodyGraph.MetadataName, which keys the manifest by the raw names. The same
    // comparison as the codec makes the same members skipped; nested types are joined by "+" and arity stays in the
    // name.
    private static string Spelled(INamedTypeSymbol type)
    {
        var parts = new Stack<string>();
        ISymbol? current = type;
        while (current is INamedTypeSymbol t)
        {
            parts.Push(t.MetadataName);
            current = t.ContainingType is { } outer ? outer : t.ContainingNamespace;
            if (current is INamedTypeSymbol) parts.Push("+");
        }
        var ns = current is INamespaceSymbol { IsGlobalNamespace: false } space ? space.ToDisplayString() + "." : "";
        return ns + string.Concat(parts);
    }

    // Whether the first field of the type that has this constant value is the field named Always.
    internal bool IsAlways(ITypeSymbol type, object value) =>
        always.GetOrAdd(type, static t => Find(t)).Matches(value);

    // The first field wins for a value several fields share, as the first match of a scan did: the constant of the
    // field named Always counts only when no field declared before it has the same constant.
    private static AlwaysValue Find(ITypeSymbol type)
    {
        var earlier = new List<object>();
        foreach (var member in type.GetMembers())
        {
            if (member is not IFieldSymbol { HasConstantValue: true, ConstantValue: { } value } field) continue;
            if (field.Name != "Always") earlier.Add(value);
            else return new AlwaysValue(earlier.Exists(v => Equals(v, value)) ? null : value);
        }
        return new AlwaysValue(null);
    }

    private sealed record AlwaysValue(object? Winner)
    {
        public bool Matches(object value) => Winner is not null && Equals(Winner, value);
    }
}
