using System;
using System.Collections.Generic;
using System.Text;

namespace Neemle.ApiLite.Generator;

// The names of the route parameters in a route template, as ASP.NET Core reads them: {name}, a constrained {name:guid},
// an optional {name?}, a default {name=value} and a catch-all {*name} or {**name}. A doubled brace ({{ or }}) is
// literal text, a parameter ends at the brace that closes it (a constraint such as regex(^[0-9]{3}$) holds braces of
// its own, so the scan counts depth), an unclosed brace names nothing, and the name is the text after the opening brace
// and its asterisks up to the first ':', '=' or '?' (a ':' or '=' that comes first belongs to the name), as ASP.NET
// reads it, so {org-id} names org-id and a word inside a constraint or a default is not a token. One reader for
// every generator, so the model hooks, APILITE040, the route roles and the OpenAPI parameters see the same
// tokens. A route value is matched ignoring case (ASP.NET does), so every consumer compares names that way.
internal static class RouteTokenReader
{
    internal static IEnumerable<string> Names(string route)
    {
        var names = new List<string>();
        var i = 0;
        while (i < route.Length)
        {
            if (route[i] == '{' && i + 1 < route.Length && route[i + 1] == '{') i += 2;
            else if (route[i] == '{') i = Parameter(route, i, names);
            else i++;
        }

        return names;
    }

    internal static IEnumerable<(string Name, string Declaration)> Parameters(string route)
    {
        var names = new List<string>();
        var i = 0;
        while (i < route.Length)
        {
            var next = i + 1;
            var found = names.Count;
            if (Doubled(route, i)) next = i + 2;
            else if (route[i] == '{') next = Parameter(route, i, names);
            if (names.Count > found) yield return (names[found], route.Substring(i + 1, next - i - 2));
            i = next;
        }
    }

    internal static string Template(string route) => Rewritten(route, name => "{" + name + "}");

    internal static string Shape(string route) => Rewritten(route, _ => "{}");

    private static string Rewritten(string route, Func<string, string> expression)
    {
        var written = new StringBuilder();
        var name = new List<string>();
        var i = 0;
        while (i < route.Length)
        {
            name.Clear();
            var next = i + 1;
            if (Doubled(route, i)) next = i + 2;
            else if (route[i] == '{') next = Parameter(route, i, name);
            if (name.Count > 0) written.Append(expression(name[0]));
            else written.Append(route, i, next - i);
            i = next;
        }

        return written.ToString();
    }

    // Reads the parameter that opens at start and returns the index after it. A brace that never closes swallows the
    // rest of the template and names nothing: ASP.NET Core refuses such a template at start-up, so nothing is served.
    private static int Parameter(string route, int start, List<string> names)
    {
        var depth = 1;
        var i = start + 1;
        while (i < route.Length && depth > 0)
        {
            if (Doubled(route, i)) i += 2;
            else
            {
                if (route[i] == '{') depth++;
                else if (route[i] == '}') depth--;
                i++;
            }
        }

        if (depth > 0) return route.Length;
        var name = NameAt(route, start + 1);
        if (name.Length > 0) names.Add(name);
        return i;
    }

    private static bool Doubled(string route, int i) =>
        i + 1 < route.Length && (route[i] == '{' || route[i] == '}') && route[i + 1] == route[i];

    // The name is whatever ASP.NET Core reads as one: hyphens, dots, spaces and any other character included, up to the
    // first ':', '=' or '?' (a first character of either of the first two belongs to the name) or a brace. The
    // parameter is closed (Parameter found its brace), so every scan below meets a character that stops it before the
    // end of the template.
    private static string NameAt(string route, int from)
    {
        var i = from;
        while (route[i] == '*') i++;
        var begin = i;
        if (route[i] == ':' || route[i] == '=') i++;
        while (!EndsName(route[i])) i++;
        return route.Substring(begin, i - begin);
    }

    private static bool EndsName(char c) => c is ':' or '=' or '?' or '{' or '}';
}
