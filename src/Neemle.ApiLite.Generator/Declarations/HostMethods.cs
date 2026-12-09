using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class HostMethods
{
    internal static string? Check(Compilation compilation, INamedTypeSymbol service, string name, HostShape shape)
    {
        var expected = "the expected signature is '" + shape.Text(name.Length == 0 ? "<method>" : name) + "'";
        var named = Named(service, name).ToList();
        if (name.Length == 0) return "no method is named; " + expected;
        if (named.Count == 0)
            return "method '" + name + "' is not declared on '" + DeclaredTypes.Short(service) + "'; " + expected;
        return named.Any(m => Matches(compilation, m, shape))
            ? null
            : "method '" + name + "' on '" + DeclaredTypes.Short(service) + "' does not match; " + expected;
    }

    internal static IEnumerable<IMethodSymbol> Named(INamedTypeSymbol service, string name) =>
        DeclaredTypes.Members(service, name).OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Ordinary);

    private static bool Matches(Compilation compilation, IMethodSymbol method, HostShape shape) =>
        !method.IsStatic
        && method.TypeParameters.Length == 0
        && method.Parameters.Length == shape.Parameters.Length
        && compilation.IsSymbolAccessibleWithin(method, compilation.Assembly)
        && DeclaredTypes.Same(method.ReturnType, shape.Return)
        && method.Parameters.Zip(shape.Parameters).All(
            p => p.First.RefKind == RefKind.None && DeclaredTypes.Same(p.First.Type, p.Second.Type));
}
