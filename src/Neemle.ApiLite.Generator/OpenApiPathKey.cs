using System;
using System.Collections.Generic;
using System.Linq;

namespace Neemle.ApiLite.Generator;

internal static class OpenApiPathKey
{
    internal static IReadOnlyDictionary<string, string> Map(IEnumerable<(string Route, string Verb)> operations)
    {
        var all = operations.ToArray();
        var colliding = new HashSet<string>(all
            .GroupBy(o => (Of(o.Route), o.Verb))
            .Where(g => g.Count() > 1)
            .SelectMany(g => g.Select(o => o.Route)));
        return all.Select(o => o.Route).Distinct().ToDictionary(r => r, r => colliding.Contains(r) ? r : Of(r));
    }

    private static string Of(string route) => "/" + RouteTokenReader.Template(route.Substring(RootLength(route)));

    private static int RootLength(string route)
    {
        if (route.StartsWith("~/", StringComparison.Ordinal)) return 2;
        return route.StartsWith("/", StringComparison.Ordinal) ? 1 : 0;
    }
}
