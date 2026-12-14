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
            return RepeatsPath(fragments) ? Apply(fragments) : fragments;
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
        var keys = items.Select(i => i.Name).ToHashSet(StringComparer.Ordinal);
        return keys.Count == items.Length ? paths : Written(Slots(items), keys);
    }

    private static bool RepeatsPath(string fragments)
    {
        using var document = Parsed(fragments);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return document.RootElement.EnumerateObject()
            .Select(member => member.Name)
            .Any(name => name.StartsWith('/') && !seen.Add(name));
    }

    private static JsonDocument Parsed(string members) => JsonDocument.Parse(
        Encoding.UTF8.GetBytes("{" + members + "}"), new JsonDocumentOptions { MaxDepth = int.MaxValue });

    private static List<(string Path, List<JsonElement> Items)> Slots(IReadOnlyList<JsonProperty> items)
    {
        var slots = new List<(string Path, List<JsonElement> Items)>();
        foreach (var item in items)
        {
            var at = slots.FindIndex(s => s.Path == item.Name && Fits(s.Items, item.Value));
            if (at < 0) slots.Add((item.Name, [item.Value]));
            else slots[at].Items.Add(item.Value);
        }

        return slots;
    }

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
            var key = used.Add(path) ? path : Numbered(path, taken);
            written.Add(Text(key) + ":" + Value(items));
        }

        return string.Join(",", written);
    }

    private static string Numbered(string path, HashSet<string> taken)
    {
        var number = 2;
        while (!taken.Add(path + "#" + number)) number++;
        return path + "#" + number;
    }

    private static string Value(List<JsonElement> items) =>
        items.Count == 1
            ? items[0].GetRawText()
            : "{" + string.Join(",", items.SelectMany(i => i.EnumerateObject()).Select(Member)) + "}";

    private static string Member(JsonProperty member) => Text(member.Name) + ":" + member.Value.GetRawText();

    private static string Text(string value) => "\"" + McpWire.J(value) + "\"";
}
