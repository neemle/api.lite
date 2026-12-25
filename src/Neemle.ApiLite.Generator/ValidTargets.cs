using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ValidTargets
{
    internal const string ShapeArray = "array";

    internal const string ShapeList = "list";

    internal const string ShapeCollection = "collection";

    internal const string ElementNullable = "nullable";

    internal const string Accepted =
        "a class or record class of this project, with no type parameters, that carries a validation attribute, or a "
        + "T[], List<T>, IReadOnlyList<T> or IReadOnlyCollection<T> of one";

    internal const string Remedy =
        "Give the member a class or record class of this project that has no type parameters and carries at least "
        + "one validation attribute (or an array or a list of one), or remove [Valid] and check the nested value in "
        + "the action";

    private const string NoRule = "it declares no validation rule that is checked";

    private sealed record Node(bool Declares, IReadOnlyList<INamedTypeSymbol> Targets);

    private sealed record Graph(IReadOnlyList<INamedTypeSymbol> Visited, IReadOnlyDictionary<ISymbol, Node> Nodes);

    internal static bool Accepts(ITypeSymbol type) => TargetOf(type) is not null;

    internal static INamedTypeSymbol? TargetOf(ITypeSymbol type) =>
        (ItemCounts.ElementOf(type) ?? type) is INamedTypeSymbol
        {
            TypeKind: TypeKind.Class, IsGenericType: false, SpecialType: SpecialType.None,
        } target ? target : null;

    internal static string ShapeOf(ITypeSymbol type) => ItemCounts.ElementOf(type) is null ? ""
        : type is IArrayTypeSymbol ? ShapeArray
        : ItemCounts.IsIndexed(type) ? ShapeList
        : ShapeCollection;

    internal static bool IsAnnotated(ITypeSymbol? type) => type?.NullableAnnotation == NullableAnnotation.Annotated;

    internal static string NullsOf(ITypeSymbol type) => IsAnnotated(ItemCounts.ElementOf(type)) ? ElementNullable : "";

    internal static MethodResolution Resolve(ValidationSite site)
    {
        var target = TargetOf(site.Type)!;
        var reason = ValidationGenerator.NoValidatorReason(target, site.From)
            ?? (Checks(target, site.From) ? null : NoRule);
        return reason is null
            ? new MethodResolution(null, [Shown(target), ShapeOf(site.Type), NullsOf(site.Type)])
            : new MethodResolution(
                Accepted + " ('" + target.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
                + "' is not one: " + reason + ")",
                []);
    }

    internal static string Shown(INamedTypeSymbol target) =>
        target.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString();

    internal static IReadOnlyList<INamedTypeSymbol> Walk(INamedTypeSymbol root, IAssemblySymbol from) =>
        Explore(root, from).Visited;

    internal static bool Checks(INamedTypeSymbol root, IAssemblySymbol from)
    {
        var graph = Explore(root, from);
        var live = new HashSet<ISymbol>(
            graph.Visited.Where(type => graph.Nodes[type].Declares || OnCycle(graph, type)),
            SymbolEqualityComparer.Default);
        bool grew;
        do
        {
            var found = graph.Visited
                .Where(type => !live.Contains(type) && graph.Nodes[type].Targets.Any(live.Contains)).ToList();
            grew = found.Count > 0;
            live.UnionWith(found);
        }
        while (grew);
        return live.Contains(root);
    }

    private static bool OnCycle(Graph graph, INamedTypeSymbol type)
    {
        foreach (var target in graph.Nodes[type].Targets)
        {
            var reached = Visit<INamedTypeSymbol>(
                target, next => graph.Nodes[next].Targets, SymbolEqualityComparer.Default);
            if (reached.Contains(type, SymbolEqualityComparer.Default)) return true;
        }

        return false;
    }

    internal static List<T> Visit<T>(T root, Func<T, IEnumerable<T>> next, IEqualityComparer<T> same)
        where T : notnull
    {
        var visited = new List<T>();
        var seen = new HashSet<T>(same);
        var pending = new Stack<T>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (!seen.Add(node)) continue;
            visited.Add(node);
            foreach (var target in next(node)) pending.Push(target);
        }

        return visited;
    }

    private static Graph Explore(INamedTypeSymbol root, IAssemblySymbol from)
    {
        var nodes = new Dictionary<ISymbol, Node>(SymbolEqualityComparer.Default);
        var visited = Visit<INamedTypeSymbol>(
            root, type => (nodes[type] = ReadNode(type, from)).Targets, SymbolEqualityComparer.Default);
        return new Graph(visited, nodes);
    }

    private static Node ReadNode(INamedTypeSymbol type, IAssemblySymbol from)
    {
        var members = ValidationGenerator.RuleProperties(type).ToList();
        var others = ValidationKinds.All.Where(kind => kind != ValidationKinds.Valid).ToList();
        return new Node(
            members.Any(property => ValidationRules.Read(property, true, others, from).Count > 0),
            [.. members
                .SelectMany(property => ValidationRules.Applied(property, true, [ValidationKinds.Valid])
                    .Select(_ => TargetOf(ValidationKinds.Valid.ValueTypeOf(property.Type))))
                .OfType<INamedTypeSymbol>()
                .Where(target => ValidationGenerator.NoValidatorReason(target, from) is null)]);
    }
}
