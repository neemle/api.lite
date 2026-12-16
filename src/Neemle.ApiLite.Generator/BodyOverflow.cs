using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class BodyOverflow
{
    internal static string Text(string root, string site, ITypeSymbol type, string cause, IAssemblySymbol host)
    {
        var definition = Element(type).OriginalDefinition;
        var message = $"The request body '{root}' reaches '{definition.ToDisplayString()}' through '{site}' {cause}, "
            + "so its schema has no end and the OpenAPI document cuts it there. Use a body type that does not nest "
            + "itself with a deeper type argument at each step (a Node<T> that holds a Node<List<T>>), for example a "
            + "list or a record of fixed depth";
        var declared = definition.ContainingAssembly;
        if (SymbolEqualityComparer.Default.Equals(declared, host)) return message;
        return message + $"; '{definition.Name}' is declared in assembly {declared.Name}, which cannot be changed "
            + "here: take a body type of your own in this action and map it to that type, or ask the owner of that "
            + "assembly to remove the nesting";
    }

    private static ITypeSymbol Element(ITypeSymbol type) =>
        type is IArrayTypeSymbol array ? Element(array.ElementType) : type;
}
