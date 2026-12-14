using System;
using System.Collections.Generic;
using System.Linq;

namespace Neemle.ApiLite.Generator;

internal static class OpenApiPathKey
{
    internal static IEnumerable<IGrouping<string, T>> Group<T>(
        IReadOnlyList<T> operations, Func<T, string> route, Func<T, string> verb)
    {
        var colliding = new HashSet<string>(operations
            .GroupBy(o => (Of(route(o)), verb(o)))
            .Where(g => g.Count() > 1)
            .SelectMany(g => g.Select(route)));
        return operations.GroupBy(o => colliding.Contains(route(o)) ? route(o) : Of(route(o)));
    }

    private static string Of(string route) => "/" + RouteTokenReader.Template(route.Substring(RootLength(route)));

    private static int RootLength(string route)
    {
        if (route.StartsWith("~/", StringComparison.Ordinal)) return 2;
        return route.StartsWith("/", StringComparison.Ordinal) ? 1 : 0;
    }
}
