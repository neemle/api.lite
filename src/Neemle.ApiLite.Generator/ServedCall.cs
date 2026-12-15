using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed record ServedCall(
    IMethodSymbol Method, bool Rest, ImmutableHashSet<INamedTypeSymbol> Declared, string Route = "",
    ImmutableHashSet<string>? Tokens = null);
