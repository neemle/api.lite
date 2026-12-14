using System.Text.Json;

namespace Neemle.ApiLite;

internal static class PathParameterNames
{
    private static readonly string[] Operations =
        ["get", "put", "post", "delete", "options", "head", "patch", "trace"];

    internal static JsonElement Under(JsonElement item, string from, string to)
    {
        var names = Changed(from, to);
        if (names.Count == 0 || item.ValueKind != JsonValueKind.Object) return item;
        using var document = JsonDocument.Parse(
            Rebuilt(item, member => Member(member, names)), new JsonDocumentOptions { MaxDepth = int.MaxValue });
        return document.RootElement.Clone();
    }

    private static Dictionary<string, string> Changed(string from, string to)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (from == to) return names;
        foreach (var (was, now) in PathTemplate.Names(from).Zip(PathTemplate.Names(to)))
            if (was != now) names[was] = now;
        return names;
    }

    private static string Member(JsonProperty member, Dictionary<string, string> names)
    {
        if (member.Name == "parameters") return Parameters(member.Value, names);
        return Operations.Contains(member.Name) && member.Value.ValueKind == JsonValueKind.Object
            ? Rebuilt(member.Value, m => m.Name == "parameters" ? Parameters(m.Value, names) : m.Value.GetRawText())
            : member.Value.GetRawText();
    }

    private static string Parameters(JsonElement list, Dictionary<string, string> names) =>
        list.ValueKind == JsonValueKind.Array
            ? "[" + string.Join(",", list.EnumerateArray().Select(p => Parameter(p, names))) + "]"
            : list.GetRawText();

    private static string Parameter(JsonElement parameter, Dictionary<string, string> names) =>
        InPath(parameter) ? Rebuilt(parameter, member => Named(member, names)) : parameter.GetRawText();

    private static string Named(JsonProperty member, Dictionary<string, string> names) =>
        member.Name == "name" && member.Value.ValueKind == JsonValueKind.String
        && names.TryGetValue(member.Value.GetString()!, out var now)
            ? PathItemMerge.Text(now)
            : member.Value.GetRawText();

    private static bool InPath(JsonElement parameter) =>
        parameter.ValueKind == JsonValueKind.Object && parameter.TryGetProperty("in", out var where)
        && where.ValueKind == JsonValueKind.String && where.ValueEquals("path");

    private static string Rebuilt(JsonElement element, Func<JsonProperty, string> value) =>
        "{" + string.Join(",", element.EnumerateObject().Select(m => PathItemMerge.Text(m.Name) + ":" + value(m)))
        + "}";
}
