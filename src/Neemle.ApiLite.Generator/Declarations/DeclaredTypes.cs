using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class DeclaredTypes
{
    internal static string Qualified(ITypeSymbol type) =>
        type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    internal static string Short(ITypeSymbol type) =>
        type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);

    internal static bool Same(ITypeSymbol left, ITypeSymbol right) =>
        SymbolEqualityComparer.Default.Equals(left, right);

    internal static string Pascal(string token) => char.ToUpperInvariant(token[0]) + token.Substring(1);

    internal static ITypeSymbol NullableOf(Compilation compilation, ITypeSymbol type) =>
        type.IsValueType ? compilation.GetSpecialType(SpecialType.System_Nullable_T).Construct(type) : type;

    internal static INamedTypeSymbol Named(Compilation compilation, string metadataName) =>
        compilation.GetTypeByMetadataName(metadataName)!;

    internal static IEnumerable<INamedTypeSymbol> Chain(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? at = type; at is not null; at = at.BaseType) yield return at;
        foreach (var inherited in type.AllInterfaces) yield return inherited;
    }

    internal static IEnumerable<ISymbol> Members(INamedTypeSymbol type, string name) =>
        Chain(type).SelectMany(t => t.GetMembers(name));
}
