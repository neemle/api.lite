using System;
using System.Collections.Generic;
using System.Linq;

namespace Neemle.ApiLite.Generator;

internal sealed record OperationCallRoute(
    string Name, bool Required, string? Default, EquatableArray<string> Constraints)
{
    internal static IEnumerable<OperationCallRoute> All(string route) =>
        RouteTokenReader.Parameters(route).Select(Read);

    internal static OperationCallRoute? Of(string route, string token) =>
        All(route).FirstOrDefault(x => string.Equals(x.Name, token, StringComparison.OrdinalIgnoreCase));

    private static OperationCallRoute Read(string declaration)
    {
        var name = RouteTokenReader.Names("{" + declaration + "}").First();
        var marks = declaration.TrimStart('*').Substring(name.Length);
        var optional = marks.EndsWith("?", StringComparison.Ordinal);
        var parts = Outside(optional ? marks.Substring(0, marks.Length - 1) : marks, '=');
        var fallback = parts.Count > 1 ? Unescaped(string.Join("=", parts.Skip(1))) : null;
        var required = !optional && fallback is null && !declaration.StartsWith("*", StringComparison.Ordinal);
        return new OperationCallRoute(
            name, required, fallback, [.. Outside(parts[0], ':').Where(x => x.Length > 0)]);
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
