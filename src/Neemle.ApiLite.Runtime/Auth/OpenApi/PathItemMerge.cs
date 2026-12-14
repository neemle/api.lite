using System.Text;
using System.Text.Json;

namespace Neemle.ApiLite;

internal static class PathItemMerge
{
    private static readonly string[] WholeItemMembers = ["parameters", "servers", "$ref"];

    internal static string Join(string fragments)
    {
        try
        {
            return Apply(fragments);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return fragments;
        }
    }

    internal static string Apply(string paths)
    {
        using var document = Parsed(paths);
        var items = document.RootElement.EnumerateObject().ToArray();
        var distinct = items.Select(Identity).ToHashSet();
        return distinct.Count == items.Length
            ? paths
            : Written(Slots(items), distinct.Select(d => d.Shape).ToHashSet(StringComparer.Ordinal));
    }

    internal static JsonDocument Parsed(string members) => JsonDocument.Parse(
        Encoding.UTF8.GetBytes("{" + members + "}"), new JsonDocumentOptions { MaxDepth = int.MaxValue });

    internal static string Text(string value) => "\"" + McpWire.J(value) + "\"";

    private static (string Shape, string Value) Identity(JsonProperty member)
    {
        var name = member.Name;
        return (PathTemplate.Shape(name), name.StartsWith('/') ? "" : member.Value.GetRawText());
    }

    private static List<(string Path, List<JsonElement> Items)> Slots(IReadOnlyList<JsonProperty> items)
    {
        var slots = new List<(string Path, List<JsonElement> Items)>();
        var ofShape = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var name = item.Name;
            var shape = PathTemplate.Shape(name);
            if (!ofShape.TryGetValue(shape, out var held)) ofShape.Add(shape, held = []);
            var path = held.Count == 0 ? name : slots[held[0]].Path;
            var value = PathParameterNames.Under(item.Value, name, path);
            var isPath = name.StartsWith('/');
            var at = held.FindIndex(i => isPath ? Fits(slots[i].Items, value) : Same(slots[i].Items[0], value));
            if (at < 0)
            {
                held.Add(slots.Count);
                slots.Add((path, [value]));
            }
            else if (isPath) slots[held[at]].Items.Add(value);
        }

        return slots;
    }

    private static bool Same(JsonElement held, JsonElement item) => held.GetRawText() == item.GetRawText();

    private static bool Fits(IReadOnlyList<JsonElement> held, JsonElement item)
    {
        if (!Shareable(item) || !held.All(Shareable)) return false;
        var names = held.SelectMany(h => h.EnumerateObject()).Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
        return !item.EnumerateObject().Any(m => names.Contains(m.Name));
    }

    private static bool Shareable(JsonElement item) =>
        item.ValueKind == JsonValueKind.Object && !WholeItemMembers.Any(name => item.TryGetProperty(name, out _));

    private static string Written(List<(string Path, List<JsonElement> Items)> slots, HashSet<string> taken)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var written = new List<string>();
        foreach (var (path, items) in slots)
        {
            var key = !path.StartsWith('/') || used.Add(path) ? path : Numbered(path, taken);
            written.Add(Text(key) + ":" + Value(items));
        }

        return string.Join(",", written);
    }

    private static string Numbered(string path, HashSet<string> taken)
    {
        var number = 2;
        while (!taken.Add(PathTemplate.Shape(path + "#" + number))) number++;
        return path + "#" + number;
    }

    private static string Value(List<JsonElement> items) =>
        items.Count == 1
            ? items[0].GetRawText()
            : "{" + string.Join(",", items.SelectMany(i => i.EnumerateObject()).Select(Member)) + "}";

    private static string Member(JsonProperty member) => Text(member.Name) + ":" + member.Value.GetRawText();
}
