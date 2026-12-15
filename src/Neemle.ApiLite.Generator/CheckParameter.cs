using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class CheckParameter
{
    private const int Limit = 256;

    internal static bool Accepts(ITypeSymbol parameter, ITypeSymbol member)
    {
        if (Same(parameter, member) || parameter.SpecialType == SpecialType.System_Object) return true;
        if (Underlying(parameter) is { } inner && Same(inner, member)) return true;
        var boxed = Underlying(member) ?? member;
        return Bases(boxed).Concat(boxed.AllInterfaces).Any(type => Same(type, parameter));
    }

    private static bool Same(ITypeSymbol left, ITypeSymbol right) => SymbolEqualityComparer.Default.Equals(left, right);

    private static ITypeSymbol? Underlying(ITypeSymbol type) =>
        type is INamedTypeSymbol { IsGenericType: true } named
        && named.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T
            ? named.TypeArguments[0]
            : null;

    private static IEnumerable<ITypeSymbol> Bases(ITypeSymbol type) => Hierarchy(type.BaseType);

    internal static IEnumerable<ITypeSymbol> Hierarchy(ITypeSymbol? type) => Chain(type).Take(Limit);

    private static IEnumerable<ITypeSymbol> Chain(ITypeSymbol? type)
    {
        for (var x = type; x is not null; x = x.BaseType) yield return x;
    }
}
