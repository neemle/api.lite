using System;
using System.Collections.Generic;
using System.Linq;

namespace Neemle.ApiLite.Generator;

internal sealed record OperationCallRoute(
    string Name, bool Required, string? Default, EquatableArray<string> Constraints)
{
    internal string? RuleOnEmpty(bool parsed) =>
        Required || parsed
            ? null
            : Constraints.FirstOrDefault(x => x != "required") ?? Constraints.FirstOrDefault();

    internal static IEnumerable<OperationCallRoute> All(string route) =>
        RouteTokenReader.Parameters(route).Select(x => Read(x.Name, x.Declaration));

    internal static OperationCallRoute Of(string route, string token) =>
        All(route).First(x => string.Equals(x.Name, token, StringComparison.OrdinalIgnoreCase));

    private static OperationCallRoute Read(string name, string declaration)
    {
        var marks = declaration.TrimStart('*').Substring(name.Length);
        var optional = marks.EndsWith("?", StringComparison.Ordinal);
        var parts = Outside(optional ? marks.Substring(0, marks.Length - 1) : marks, '=');
        var fallback = parts.Count > 1 ? Unescaped(string.Join("=", parts.Skip(1))) : null;
        string[] constraints =
        [
            .. Outside(parts[0], ':').Where(x => x.Length > 0)
                .Select(x => x.IndexOf('(') < 0 ? x.ToLowerInvariant() : x),
        ];
        var open = fallback is not null
            || declaration.StartsWith("*", StringComparison.Ordinal) && constraints.Length == 0;
        var required = !optional && (constraints.Contains("required") || !open);
        return new OperationCallRoute(name, required, fallback, [.. constraints]);
    }

    private static List<string> Outside(string text, char separator)
    {
        var parts = new List<string>();
        var depth = 0;
        var from = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '(') depth++;
            else if (text[i] == ')') depth--;
            else if (depth == 0 && text[i] == separator)
            {
                parts.Add(text.Substring(from, i - from));
                from = i + 1;
            }
        }

        parts.Add(text.Substring(from));
        return parts;
    }

    private static string Unescaped(string text) => text.Replace("{{", "{").Replace("}}", "}");
}
