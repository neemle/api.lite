using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// The names of the class of an attribute, in one place. An attribute whose class does not resolve has no name (a
// compilation under edit holds such attributes); the generators never match one. Each rule takes the class itself in an
// overload of its own, so the case of no class is asked of the rule and not of a compilation that cannot make one.
internal static class AttributeNames
{
    // The display name of the attribute's class, null when it has none.
    internal static string? ClassName(this AttributeData attribute) => DisplayName(attribute.AttributeClass);

    internal static string? DisplayName(INamedTypeSymbol? type) => type?.ToDisplayString();

    // The metadata name of the attribute's class (SymbolNames.MetadataName), null when it has none.
    internal static string? MetadataClassName(this AttributeData attribute) => MetadataName(attribute.AttributeClass);

    internal static string? MetadataName(INamedTypeSymbol? type) =>
        type is null ? null : SymbolNames.MetadataName(type);

    // The simple name of the attribute's class, null when it has none.
    internal static string? ClassSimpleName(this AttributeData attribute) => SimpleName(attribute.AttributeClass);

    internal static string? SimpleName(INamedTypeSymbol? type) => type?.Name;

    // The class of the attribute when it resolves: an error type is no class.
    internal static INamedTypeSymbol? ResolvedClass(this AttributeData attribute) => Resolved(attribute.AttributeClass);

    internal static INamedTypeSymbol? Resolved(INamedTypeSymbol? type) =>
        type is { TypeKind: not TypeKind.Error } ? type : null;
}
