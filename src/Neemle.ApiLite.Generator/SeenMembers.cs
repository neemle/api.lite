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
    internal static string Key(INamedTypeSymbol type) => Prefix + BodyGraph.MetadataName(type);

    internal static ImmutableArray<string> Members(INamedTypeSymbol type, ImmutableArray<string> ignoreNames) =>
        [.. type.OriginalDefinition.GetMembers().OfType<IPropertySymbol>()
            .Where(p => !p.IsStatic
                && p.Parameters.Length == 0
                && p.DeclaredAccessibility == Accessibility.Public
                && p.GetMethod is { DeclaredAccessibility: Accessibility.Public }
                && !Skipped(p, ignoreNames))
            .Select(p => p.Name)
            .Order(StringComparer.Ordinal)];

    // json.lite's Planner.Ignore, which treats a configured ignore name like a built-in one: the first attribute of the
    // first name in list order that any attribute of the property matches decides, the class matched by its metadata
    // name (Ns.Outer+Nested), never by its display name. The condition is the named argument Condition, else a single
    // enum constructor argument; none means Always. The enum FIELD whose value it is decides: only Always skips the
    // member, so Never, WhenWritingNull, WhenWritingDefault and a value json.lite does not know keep it on the wire.
    private static bool Skipped(IPropertySymbol property, ImmutableArray<string> ignoreNames)
    {
        if (ignoreNames.IsDefaultOrEmpty) return false;
        var attributes = property.GetAttributes();
        foreach (var name in ignoreNames)
            foreach (var attribute in attributes)
                if (attribute.AttributeClass is { TypeKind: not TypeKind.Error } type && NameOf(type) == name)
                    return Always(attribute);
        return false;
    }

    // The name json.lite compares a configured attribute name with: Planner.MetadataName (src/Emit/Planner.cs), which
    // writes the namespace with ToDisplayString, so a namespace whose name is a keyword is spelt as C# spells it
    // (@event.HideAttribute), unlike BodyGraph.MetadataName, which keys the manifest by the raw names. The same
    // comparison as the codec makes the same members skipped; nested types are joined by "+" and arity stays in the
    // name.
    private static string NameOf(INamedTypeSymbol type)
    {
        var parts = new System.Collections.Generic.Stack<string>();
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

    private static bool Always(AttributeData attribute)
    {
        var condition = attribute.NamedArguments.FirstOrDefault(a => a.Key == "Condition").Value;
        // A Condition that is an array is no enum value (reading its Value throws): the member stays listed.
        if (condition.Kind == TypedConstantKind.Array) return false;
        if ((condition.IsNull || condition.Value is null) && attribute.ConstructorArguments.Length == 1
            && attribute.ConstructorArguments[0].Kind == TypedConstantKind.Enum)
            condition = attribute.ConstructorArguments[0];
        if (condition.IsNull || condition.Value is null) return true;
        var field = condition.Type!.GetMembers().OfType<IFieldSymbol>()
            .FirstOrDefault(f => Equals(f.ConstantValue, condition.Value))?.Name;
        return field == "Always";
    }
}
