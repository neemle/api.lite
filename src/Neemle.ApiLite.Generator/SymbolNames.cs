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

    // The name json.lite compares a configured attribute name with. Since Neemle.JsonLite 0.1.1 that is its own
    // Planner.MetadataName (src/Emit/Planner.cs): the raw metadata names, a namespace whose name is a keyword written
    // without the @ (event.HideAttribute), nested types joined by "+" and the arity in the name: exactly MetadataName.
    // (0.1.0-pre.6 compared the ToDisplayString spelling, @event.HideAttribute.) One rule, so the codec and every
    // reader of its configuration skip the same members.
    internal static string CodecName(INamedTypeSymbol type) => MetadataName(type);

    // The namespace a generated file declares for a type: empty for the global namespace, whose display string
    // "<global namespace>" is no C#. A file writer declares no namespace for an empty one (CsEmit.Document).
    internal static string DeclaredName(this INamespaceSymbol ns) => ns.IsGlobalNamespace ? "" : ns.ToDisplayString();

    // The qualified name of a type of the namespace DeclaredName gave: just the name when that is empty.
    internal static string Qualified(string ns, string type) => ns.Length == 0 ? type : ns + "." + type;
}
