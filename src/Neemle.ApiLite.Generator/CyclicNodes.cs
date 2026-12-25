using System;
using System.Collections.Generic;

namespace Neemle.ApiLite.Generator;

internal sealed class CyclicNodes<T> where T : notnull
{
    private readonly Func<T, IEnumerable<T>> next;
    private readonly IEqualityComparer<T> same;
    private readonly Dictionary<T, int> order;
    private readonly Dictionary<T, int> low;
    private readonly HashSet<T> onOpen;
    private readonly HashSet<T> cyclic;
    private readonly Stack<T> open = new();
    private readonly Stack<(T Node, IEnumerator<T> Targets)> pending = new();

    private CyclicNodes(Func<T, IEnumerable<T>> next, IEqualityComparer<T> same)
    {
        this.next = next;
        this.same = same;
        order = new Dictionary<T, int>(same);
        low = new Dictionary<T, int>(same);
        onOpen = new HashSet<T>(same);
        cyclic = new HashSet<T>(same);
    }

    internal static HashSet<T> Of(IEnumerable<T> nodes, Func<T, IEnumerable<T>> next, IEqualityComparer<T> same)
    {
        var search = new CyclicNodes<T>(next, same);
        foreach (var root in nodes)
            if (!search.order.ContainsKey(root)) search.From(root);
        return search.cyclic;
    }

    private void From(T root)
    {
        Enter(root);
        while (pending.Count > 0)
        {
            var (node, targets) = pending.Peek();
            if (targets.MoveNext()) Step(node, targets.Current);
            else Leave(node);
        }
    }

    private void Enter(T node)
    {
        var index = order.Count;
        order[node] = index;
        low[node] = index;
        open.Push(node);
        onOpen.Add(node);
        pending.Push((node, next(node).GetEnumerator()));
    }

    private void Step(T node, T target)
    {
        if (same.Equals(node, target)) cyclic.Add(node);
        if (!order.ContainsKey(target)) Enter(target);
        else if (onOpen.Contains(target)) low[node] = Math.Min(low[node], order[target]);
    }

    private void Leave(T node)
    {
        pending.Pop().Targets.Dispose();
        if (pending.Count > 0) low[pending.Peek().Node] = Math.Min(low[pending.Peek().Node], low[node]);
        if (low[node] != order[node]) return;
        var component = new List<T>();
        T member;
        do
        {
            member = open.Pop();
            onOpen.Remove(member);
            component.Add(member);
        }
        while (!same.Equals(member, node));
        if (component.Count > 1) cyclic.UnionWith(component);
    }
}
