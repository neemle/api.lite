using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// What the predicate works out per symbol and would otherwise repeat per property: the metadata name of an attribute
// class (the one place such a name is made for the ignore match) and, per condition type, which field a constant
// stands for. A caller owns one and passes it to every Members call of a run (a generator pass, a compilation); it
// holds symbols, so it is never static and never outlives the run. Both maps fill on first use; a concurrent analyzer
// may share one. Nothing here is keyed by a value the source supplies: a constant is compared, never hashed.
internal sealed class SeenMembersCache
{
    private readonly ConcurrentDictionary<INamedTypeSymbol, string> names = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<ITypeSymbol, Conditions> kinds = new(SymbolEqualityComparer.Default);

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

    // What the condition constant of this enum type makes of a member: the kind of the FIRST field of the type that has
    // that constant value, by the field's name (Always, WhenWritingNull, WhenWritingDefault; Never and a name the codec
    // does not know leave the member in), as json.lite's Planner reads it. Compared, never hashed.
    internal IgnoreKind KindOf(ITypeSymbol type, object value) =>
        kinds.GetOrAdd(type, static t => Fields(t)).KindOf(value);

    private static Conditions Fields(ITypeSymbol type)
    {
        var fields = new List<(object Value, IgnoreKind Kind)>();
        foreach (var member in type.GetMembers())
        {
            if (member is not IFieldSymbol { HasConstantValue: true, ConstantValue: { } value } field) continue;
            if (!fields.Exists(f => Equals(f.Value, value))) fields.Add((value, Named(field.Name)));
        }
        return new Conditions(fields);
    }

    private static IgnoreKind Named(string field) => field switch
    {
        "Always" => IgnoreKind.Always,
        "WhenWritingNull" => IgnoreKind.WhenWritingNull,
        "WhenWritingDefault" => IgnoreKind.WhenWritingDefault,
        _ => IgnoreKind.None,
    };

    private sealed record Conditions(List<(object Value, IgnoreKind Kind)> Fields)
    {
        public IgnoreKind KindOf(object value) =>
            Fields.Find(f => Equals(f.Value, value)) is { Value: not null } found ? found.Kind : IgnoreKind.None;
    }
}
