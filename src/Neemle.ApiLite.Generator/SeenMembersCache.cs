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
internal sealed class SeenMembersCache(bool perDeclaration = false)
{
    // How the JSON path reads an ignore attribute across an override chain (WireIgnore.PerDeclaration), which every
    // Ignore, Written and Members call made with this cache follows: false is json.lite's slot policy.
    internal bool PerDeclaration { get; } = perDeclaration;

    private readonly ConcurrentDictionary<INamedTypeSymbol, string> names = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<ITypeSymbol, Conditions> kinds = new(SymbolEqualityComparer.Default);

    // The metadata name of an attribute's class, null for a class that does not resolve (it matches no name). A
    // constructed generic (Hide<A>, Hide<B>) has the name of its definition, so the definition is the key.
    internal string? NameOf(AttributeData attribute) => NameOf(attribute.AttributeClass);

    internal string? NameOf(INamedTypeSymbol? type) =>
        AttributeNames.Resolved(type) is { } resolved
            ? names.GetOrAdd(resolved.OriginalDefinition, static t => SymbolNames.CodecName(t))
            : null;

    // What the condition constant of this enum type makes of a member: the kind of the FIRST field of the type with one
    // of the four names json.lite knows (Always, Never, WhenWritingNull, WhenWritingDefault) that has that constant
    // value, as json.lite's Planner reads it: another name for the same value (an alias declared first) does not hide
    // one of them. Never leaves the member in, as a decision (None); a value no such field has is null, a condition the
    // codec does not know (it reports JSONLITE004 and keeps the member). Compared, never hashed.
    internal IgnoreKind? KindOf(ITypeSymbol type, object value) =>
        kinds.GetOrAdd(type, static t => Fields(t)).KindOf(value);

    private static Conditions Fields(ITypeSymbol type)
    {
        var fields = new List<(object Value, IgnoreKind Kind)>();
        foreach (var member in type.GetMembers())
        {
            if (member is not IFieldSymbol { HasConstantValue: true, ConstantValue: { } value } field) continue;
            if (Named(field.Name) is { } kind && !fields.Exists(f => Equals(f.Value, value))) fields.Add((value, kind));
        }
        return new Conditions(fields);
    }

    private static IgnoreKind? Named(string field) => field switch
    {
        "Always" => IgnoreKind.Always,
        "Never" => IgnoreKind.None,
        "WhenWritingNull" => IgnoreKind.WhenWritingNull,
        "WhenWritingDefault" => IgnoreKind.WhenWritingDefault,
        _ => null,
    };

    private sealed record Conditions(List<(object Value, IgnoreKind Kind)> Fields)
    {
        public IgnoreKind? KindOf(object value) =>
            Fields.Find(f => Equals(f.Value, value)) is { Value: not null } found ? found.Kind : null;
    }
}
