using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// The types the ApiLite artifacts read, as the generators of this package see them: the source-declared types the codec
// plan starts from, and the MCP body shapes, which the codec never roots. It is a SUPERSET of the codec plan's roots:
// CodecRoots is what JsonCodecGenerator.Roots returns (the one place that rule lives), McpShapes is what
// McpToolGenerator binds member by member, and Types is both. Every entry is a type definition declared in this
// compilation's own source, so a closed generic stands for its definition and a type of a referenced assembly never
// appears. The graph stops at those roots: the types they reach (base types, element and value types) are a later step.
internal static class BodyGraph
{
    internal sealed record Result(
        ImmutableArray<INamedTypeSymbol> CodecRoots,
        ImmutableArray<INamedTypeSymbol> McpShapes,
        ImmutableArray<INamedTypeSymbol> Types);

    // rootAttributes is the JsonLiteRootAttributes list: JsonCodecGenerator.RootAttributesOf reads it from the options,
    // the one reader the codec generator itself uses.
    internal static Result Of(
        Compilation compilation, ApiLiteBindings bindings, ImmutableArray<string> rootAttributes,
        CancellationToken cancellation = default)
    {
        var codec = Declared(compilation, JsonCodecGenerator.Roots(compilation, bindings, rootAttributes, cancellation)
            .Select(Unwrapped));
        var shapes = Declared(compilation, McpShapesOf(compilation, bindings, cancellation));
        return new Result(codec, shapes, Declared(compilation, codec.Concat(shapes)));
    }

    // The key a type is known by: the name a compilation resolves with GetTypeByMetadataName (Ns.Outer+Inner`1).
    internal static string MetadataName(INamedTypeSymbol type)
    {
        var name = type.MetadataName;
        for (var outer = type.ContainingType; outer is not null; outer = outer.ContainingType)
            name = outer.MetadataName + "+" + name;
        for (var ns = type.ContainingNamespace; ns is { IsGlobalNamespace: false }; ns = ns.ContainingNamespace)
            name = ns.MetadataName + "." + name;
        return name;
    }

    private static ITypeSymbol Unwrapped(ITypeSymbol type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
            ? nullable.TypeArguments[0]
            : type;

    // The MCP body shapes, mirroring the order the tool wrapper decides in: a parameter that carries the caller or the
    // token is no shape, a set of shapes contributes its element, a type one argument binds or the wrapper refuses is
    // no shape, and any other type with a positional constructor is one. A shape reaches the element of each set among
    // its members. Shapes are walked as definitions, so a generic that nests itself with a growing argument still ends.
    private static IEnumerable<ITypeSymbol> McpShapesOf(
        Compilation compilation, ApiLiteBindings bindings, CancellationToken cancellation)
    {
        var binder = new McpToolGenerator(bindings);
        var shapes = new List<ITypeSymbol>();
        void Add(INamedTypeSymbol shape)
        {
            var definition = shape.OriginalDefinition;
            if (shapes.Contains(definition, SymbolEqualityComparer.Default)) return;
            shapes.Add(definition);
            foreach (var member in McpToolGenerator.Positional(definition))
                if (McpToolGenerator.ShapeSetElement(member.Type) is { } element) Add(element);
        }

        foreach (var action in McpToolGenerator.Actions(compilation))
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (var p in action.Parameters)
            {
                if (McpToolGenerator.Carries(p, McpToolGenerator.CurrentUserAttribute)
                    || McpToolGenerator.Carries(p, McpToolGenerator.CurrentPatAttribute)) continue;
                if (McpToolGenerator.ShapeSetElement(p.Type) is { } element) Add(element);
                else if (!binder.BindsOneArgument(p.Type)
                         && binder.ClearableRefusal(p.Type) is null && McpToolGenerator.SetRefusal(p.Type) is null
                         && p.Type is INamedTypeSymbol shape
                         && McpToolGenerator.Positional(shape).Length > 0) Add(shape);
            }
        }
        return shapes;
    }

    // Definitions declared in the source of this compilation, once each, in display-name order.
    private static ImmutableArray<INamedTypeSymbol> Declared(Compilation compilation, IEnumerable<ITypeSymbol> types) =>
        types
            .OfType<INamedTypeSymbol>()
            .Select(t => t.OriginalDefinition)
            .Where(t => t.TypeKind != TypeKind.Error
                        && !t.DeclaringSyntaxReferences.IsEmpty
                        && SymbolEqualityComparer.Default.Equals(t.ContainingAssembly, compilation.Assembly))
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            .OrderBy(t => t.ToDisplayString(), System.StringComparer.Ordinal)
            .ToImmutableArray();
}
