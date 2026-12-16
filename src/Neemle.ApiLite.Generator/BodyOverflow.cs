using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class BodyOverflow
{
    internal static string Deep(string root, string site, ITypeSymbol type, IAssemblySymbol host)
    {
        var definition = Element(type).OriginalDefinition;
        var message = $"The request body '{root}' reaches '{definition.ToDisplayString()}' through '{site}' more than "
            + $"{OpenApiBodySchema.MaxDepth} levels deep, so the OpenAPI document describes the body down to that "
            + "depth and cuts it there. A type that nests itself with a deeper type argument at each step (a "
            + "Node<T> that holds a Node<List<T>>) never ends, and a chain of distinct types is finite but deeper "
            + "than the walk goes. Use a body type that does not nest itself with a deeper type argument at each "
            + "step, or one of fixed, shallower depth, for example a list or a record of fixed depth";
        return Owner(message, definition, host, "remove the nesting");
    }

    internal static string Wide(string root, string site, ITypeSymbol type, IAssemblySymbol host)
    {
        var definition = Element(type).OriginalDefinition;
        var message = $"The request body '{root}' makes the bodies of its controller reach more than "
            + $"{OpenApiBodySchema.MaxTypes} distinct types ('{definition.ToDisplayString()}', reached through "
            + $"'{site}', is the first one over), so the OpenAPI document cuts it there. Either the body is that "
            + "wide or it nests itself with a deeper type argument at each step (a Node<T> that holds a "
            + "Node<List<T>>) and never ends. Use a body type that does not nest itself that way, split the action "
            + "into actions that take a part of the body each, or leave out the members the request does not carry "
            + "([JsonIgnore] members are not described)";
        return Owner(message, definition, host, "narrow that type");
    }

    private static string Owner(string message, ITypeSymbol definition, IAssemblySymbol host, string ask)
    {
        var declared = definition.ContainingAssembly;
        if (SymbolEqualityComparer.Default.Equals(declared, host) || OpenApiBodySchema.Referable(definition) is null)
            return message;
        return message + $"; '{definition.Name}' is declared in assembly {declared.Name}, which cannot be changed "
            + $"here: take a body type of your own in this action and map it to that type, or ask the owner of that "
            + $"assembly to {ask}";
    }

    private static ITypeSymbol Element(ITypeSymbol type) =>
        type is IArrayTypeSymbol array ? Element(array.ElementType) : type;
}
