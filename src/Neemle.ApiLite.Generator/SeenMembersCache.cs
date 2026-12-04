using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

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
