using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed record HostShape(ITypeSymbol Return, ImmutableArray<(string Name, ITypeSymbol Type)> Parameters)
{
    internal string Text(string method) =>
        DeclaredTypes.Short(Return) + " " + method + "("
        + string.Join(", ", Parameters.Select(p => DeclaredTypes.Short(p.Type) + " " + p.Name)) + ")";
}
