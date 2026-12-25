using System;
using System.Collections.Generic;
using System.Linq;

namespace Neemle.ApiLite.Generator;

internal static class ValidCycles
{
    internal static string Member(string holder, string member) => holder + "." + member;

    internal static (string Holder, ValidationRule Rule, string Name, string Path)[] Find(
        (string TypeFull, ValidationRule[] Rules)[] types)
    {
        var edges = types
            .SelectMany(type => type.Rules.Where(rule => rule.Kind == ValidationKinds.ValidKind)
                .Select(rule => (Holder: type.TypeFull, Rule: rule)))
            .ToLookup(edge => edge.Holder, edge => edge.Rule, StringComparer.Ordinal);
        return [.. edges.SelectMany(held => held
            .Select(rule => (
                Holder: held.Key, Rule: rule, Name: Member(held.Key, rule.Member),
                Back: Back(edges, rule.Args[0], held.Key)))
            .Where(found => found.Back is not null)
            .Select(found => (found.Holder, found.Rule, found.Name, found.Name + " -> " + found.Back)))];
    }

    private static string? Back(ILookup<string, ValidationRule> edges, string from, string to)
    {
        var came = new Dictionary<string, (string Node, string Member)>(StringComparer.Ordinal);
        var pending = new Queue<string>();
        pending.Enqueue(from);
        while (pending.Count > 0)
        {
            var node = pending.Dequeue();
            if (node == to) return Named(came, from, to);
            foreach (var rule in edges[node].OrderBy(rule => rule.Member, StringComparer.Ordinal))
            {
                var next = rule.Args[0];
                if (next == from || came.ContainsKey(next)) continue;
                came[next] = (node, rule.Member);
                pending.Enqueue(next);
            }
        }

        return null;
    }

    private static string Named(Dictionary<string, (string Node, string Member)> came, string from, string to)
    {
        var hops = new Stack<string>();
        for (var at = to; at != from; at = came[at].Node) hops.Push(Member(came[at].Node, came[at].Member));
        return string.Join(" -> ", hops.Append(to));
    }
}
