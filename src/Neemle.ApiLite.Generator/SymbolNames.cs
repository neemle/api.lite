using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// The two names the generators give a type, in one place that depends on nothing else of the generators (it used to
// live in BodyGraph, which made every caller of it reach the body graph and the tool generator).
internal static class SymbolNames
{
    // The key a type is known by: the name a compilation resolves with GetTypeByMetadataName (Ns.Outer+Inner`1), made
    // of the raw metadata names, so a namespace whose name is a keyword is written without the @.
    internal static string MetadataName(INamedTypeSymbol type)
    {
        var name = type.MetadataName;
        for (var outer = type.ContainingType; outer is not null; outer = outer.ContainingType)
            name = outer.MetadataName + "+" + name;
        for (var ns = type.ContainingNamespace; ns is { IsGlobalNamespace: false }; ns = ns.ContainingNamespace)
            name = ns.MetadataName + "." + name;
        return name;
    }

    // The name json.lite compares a configured attribute name with: Planner.MetadataName (src/Emit/Planner.cs), which
    // writes the namespace with ToDisplayString, so a namespace whose name is a keyword is spelt as C# spells it
    // (@event.HideAttribute), unlike MetadataName, which keys the manifest by the raw names. The same comparison as the
    // codec makes the same members skipped; nested types are joined by "+" and arity stays in the name.
    internal static string CodecName(INamedTypeSymbol type)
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
}
