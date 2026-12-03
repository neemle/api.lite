using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// The types the ApiLite artifacts read, as the generators of this package see them: the source-declared types the codec
// plan starts from, the MCP body shapes, which the codec never roots, and every source-declared type either reaches.
// It is a SUPERSET of the codec plan: CodecRoots is what JsonCodecGenerator.Roots returns (the one place that rule
// lives), McpShapes is what McpToolGenerator binds member by member, and Types is both plus what they reach, which
// holds what the plan never registers (an MCP shape, a base type). Equality with the plan is asserted on CodecRoots
// alone; for the rest the relation is containment: every source-declared type the plan registers is in Types. Every
// entry is a type definition declared in this compilation's own source, so a closed generic stands for its definition
// and a type of a referenced assembly never appears.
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
        var roots = JsonCodecGenerator.Roots(compilation, bindings, rootAttributes, cancellation);
        var codec = Declared(compilation, roots.Select(Unwrapped));
        var shapeTypes = McpShapesOf(compilation, bindings, cancellation);
        var shapes = Declared(compilation, shapeTypes);
        var reached = Reachable(compilation, roots.Concat(shapeTypes), cancellation);
        return new Result(codec, shapes, Declared(compilation, codec.Concat(shapes).Concat(reached)));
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
    // its members. Each shape is kept as met (Wrapper<Item> keeps its argument for the walk of what a shape reaches)
    // and is walked as its definition, so a generic that nests itself with a growing argument still ends.
    private static IEnumerable<ITypeSymbol> McpShapesOf(
        Compilation compilation, ApiLiteBindings bindings, CancellationToken cancellation)
    {
        var binder = new McpToolGenerator(bindings);
        var shapes = new List<ITypeSymbol>();
        void Add(INamedTypeSymbol shape)
        {
            if (shapes.Contains(shape, SymbolEqualityComparer.Default)) return;
            shapes.Add(shape);
            foreach (var member in McpToolGenerator.Positional(shape.OriginalDefinition))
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

    // The source-declared types the starts reach, as definitions. A type reaches the types of its public instance
    // properties and its base type, so the properties a base type declares are walked as the base type's; an array
    // reaches its element; a closed generic reaches its type arguments (the element of a List<T>, the underlying type
    // of a Nullable<T> or an Optional<T>, the argument of a source or referenced generic whose members the plan reads),
    // a dictionary only its value, and a type nested in a generic also those of its outer types. A type with no
    // declaration in this compilation's source is a stop node: it is neither returned nor walked into (what it names
    // of its own is never a source type), and each definition is walked once, so a type that holds itself ends. The
    // properties are read whatever ignore attribute they carry: Types may hold more than the plan registers, never
    // less.
    private static IEnumerable<INamedTypeSymbol> Reachable(
        Compilation compilation, IEnumerable<ITypeSymbol> starts, CancellationToken cancellation)
    {
        var reached = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var pending = new Stack<ITypeSymbol>(starts);
        while (pending.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var type = pending.Pop();
            if (type is IArrayTypeSymbol array)
            {
                pending.Push(array.ElementType);
                continue;
            }
            if (type is not INamedTypeSymbol named) continue;
            foreach (var argument in ArgumentsOf(named)) pending.Push(argument);
            var definition = named.OriginalDefinition;
            if (!IsDeclaredHere(compilation, definition)) continue;
            if (!reached.Add(definition)) continue;
            foreach (var property in definition.GetMembers().OfType<IPropertySymbol>().Where(IsWireProperty))
                pending.Push(property.Type);
            if (definition.BaseType is { } baseType) pending.Push(baseType);
        }
        return reached;
    }

    private static readonly ImmutableHashSet<string> Dictionaries = ImmutableHashSet.Create(
        System.StringComparer.Ordinal,
        "System.Collections.Generic.Dictionary`2",
        "System.Collections.Generic.IDictionary`2",
        "System.Collections.Generic.IReadOnlyDictionary`2");

    // The type arguments of the type and of the types that contain it (Outer<Item>.Inner holds Item through Outer).
    private static IEnumerable<ITypeSymbol> ArgumentsOf(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (Dictionaries.Contains(MetadataName(current.OriginalDefinition)))
            {
                yield return current.TypeArguments[1];
                continue;
            }
            foreach (var argument in current.TypeArguments) yield return argument;
        }
    }

    private static bool IsWireProperty(IPropertySymbol property) =>
        property is { IsStatic: false, IsIndexer: false, DeclaredAccessibility: Accessibility.Public };

    private static bool IsDeclaredHere(Compilation compilation, INamedTypeSymbol type) =>
        type.TypeKind != TypeKind.Error
        && !type.DeclaringSyntaxReferences.IsEmpty
        && SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly);

    // Definitions declared in the source of this compilation, once each, in display-name order.
    private static ImmutableArray<INamedTypeSymbol> Declared(Compilation compilation, IEnumerable<ITypeSymbol> types) =>
        types
            .OfType<INamedTypeSymbol>()
            .Select(t => t.OriginalDefinition)
            .Where(t => IsDeclaredHere(compilation, t))
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            .OrderBy(t => t.ToDisplayString(), System.StringComparer.Ordinal)
            .ToImmutableArray();
}
