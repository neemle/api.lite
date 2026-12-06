using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Neemle.ApiLite.Generator;

// The names of the route parameters in a route template, as ASP.NET Core spells them: {name}, a constrained {name:guid},
// an optional {name?}, a default {name=value} and a catch-all {*name} or {**name}. One reader for every generator, so
// the tenant and scope hooks, APILITE040 and the OpenAPI parameters all see the same tokens: a token written in any of
// those forms is still a route value the endpoint binds, and a reader that missed it would leave the route unguarded.
internal static class RouteTokenReader
{
    private static readonly Regex Token = new(@"\{\*{0,2}(\w+)[^}]*\}", RegexOptions.CultureInvariant);

    internal static IEnumerable<string> Names(string route) =>
        Token.Matches(route).Cast<Match>().Select(m => m.Groups[1].Value);
}
