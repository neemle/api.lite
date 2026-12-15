using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ValidatorAccess
{
    internal const string Hidden = "it is private, protected or file-local, or nested in such a type";

    internal const string Obsolete = "it is obsolete as an error, or nested in such a type";

    internal const string ObsoleteMember = "it is obsolete as an error";

    internal static IEnumerable<INamedTypeSymbol> Enclosing(INamedTypeSymbol type)
    {
        for (var x = type; x is not null; x = x.ContainingType) yield return x;
    }

    internal static string? Unnameable(INamedTypeSymbol type)
    {
        var chain = Enclosing(type).ToList();
        if (chain.Any(IsHidden)) return Hidden;
        return chain.Any(ObsoleteError) ? Obsolete : null;
    }

    internal static bool ObsoleteProperty(IPropertySymbol property)
    {
        for (var x = property; x is not null; x = x.OverriddenProperty)
            if (ObsoleteError(x) || (x.GetMethod is { } getter && ObsoleteError(getter)))
                return true;
        return false;
    }

    internal static string FileScope(INamedTypeSymbol type) =>
        Enclosing(type).FirstOrDefault(x => x.IsFileLocal)?.Locations
            .First(location => location.IsInSource).SourceTree!.FilePath ?? "";

    private static bool IsHidden(INamedTypeSymbol type) =>
        type.IsFileLocal || type.DeclaredAccessibility
            is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal);

    internal static bool ObsoleteError(ISymbol symbol) => symbol.GetAttributes().Any(attribute =>
        attribute.ClassName() == "System.ObsoleteAttribute"
        && attribute.ConstructorArguments is [_, { Value: true }]);
}
