using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class HostMembers
{
    internal static ImmutableArray<ISymbol> ThroughBases(this INamedTypeSymbol type, string name)
    {
        for (var t = type; t is not null; t = t.BaseType)
        {
            var found = t.GetMembers(name);
            if (found.Length > 0) return found;
        }
        return ImmutableArray<ISymbol>.Empty;
    }
}
