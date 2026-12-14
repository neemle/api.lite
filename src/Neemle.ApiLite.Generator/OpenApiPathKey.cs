using System;
using System.Collections.Generic;
using System.Linq;

namespace Neemle.ApiLite.Generator;

internal static class OpenApiPathKey
{
    internal static IEnumerable<(string Key, T[] Operations)> Group<T>(
        IReadOnlyList<T> operations, Func<T, string> route, Func<T, string> verb, Func<T, string, T> under)
    {
        var slots = Slots(operations, route, verb);
        var taken = new HashSet<string>(
            slots.Select(s => RouteTokenReader.Shape(s.Path)), StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (path, held) in slots)
        {
            var key = used.Add(path) ? path : Numbered(path, taken);
            yield return (key, held.Select(o => under(o, path)).ToArray());
        }
    }

    private static List<(string Path, List<T> Operations)> Slots<T>(
        IReadOnlyList<T> operations, Func<T, string> route, Func<T, string> verb)
    {
        var slots = new List<(string Path, List<T> Operations)>();
        var ofShape = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var item in Items(operations, route, verb))
        {
            var written = Of(route(item[0]));
            var shape = RouteTokenReader.Shape(written);
            if (!ofShape.TryGetValue(shape, out var held)) ofShape.Add(shape, held = new List<int>());
            var verbs = item.Select(verb).ToArray();
            var at = held.FindIndex(i => !slots[i].Operations.Select(verb).Intersect(verbs).Any());
            if (at >= 0) slots[held[at]].Operations.AddRange(item);
            else
            {
                var path = held.Count == 0 ? written : slots[held[0]].Path;
                held.Add(slots.Count);
                slots.Add((path, item));
            }
        }

        return slots;
    }

    private static IEnumerable<List<T>> Items<T>(
        IReadOnlyList<T> operations, Func<T, string> route, Func<T, string> verb)
    {
        var stated = new Dictionary<(string, string), int>();
        var turns = operations.Select(o =>
        {
            stated.TryGetValue((route(o), verb(o)), out var turn);
            stated[(route(o), verb(o))] = turn + 1;
            return (Operation: o, Item: (route(o), turn));
        }).ToList();
        return turns.GroupBy(t => t.Item, t => t.Operation).Select(g => g.ToList());
    }

    private static string Numbered(string path, HashSet<string> taken)
    {
        var number = 2;
        while (!taken.Add(RouteTokenReader.Shape(path + "#" + number))) number++;
        return path + "#" + number;
    }

    private static string Of(string route) => "/" + RouteTokenReader.Template(route.Substring(RootLength(route)));

    private static int RootLength(string route)
    {
        if (route.StartsWith("~/", StringComparison.Ordinal)) return 2;
        return route.StartsWith("/", StringComparison.Ordinal) ? 1 : 0;
    }
}
