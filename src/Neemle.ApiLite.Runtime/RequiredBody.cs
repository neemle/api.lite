using System.Collections.Concurrent;
using System.ComponentModel;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

// The first required member a request body leaves out, or sends as null where its type has none, as the answer the
// endpoint gives. A body the walk cannot read is the codec's to refuse.
[EditorBrowsable(EditorBrowsableState.Never)]
public static class RequiredBody
{
    private const int Present = 1;
    private const int NotNull = 2;

    private static readonly ConcurrentDictionary<string, JsonElement> Shapes = new(StringComparer.Ordinal);

    public static async Task<string?> FindAsync(HttpRequest request, string shape, bool ignoreCase, int maxDepth = 0)
    {
        var sent = await RequestBody.BufferAsync(request);
        RequestBody.TryCharset(request.ContentType, lenient: true, out var charset);
        if (RequestBody.Utf8Text(sent, charset) is not { } utf8) return null;
        try
        {
            using var document = JsonDocument.Parse(utf8, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = maxDepth,
            });
            if (!JsonText.IsWellFormed(document.RootElement)) return null;
            var found = Walk(document.RootElement, Shapes.GetOrAdd(shape, Parse), ignoreCase);
            return found is null ? null : ValidationResponse.ErrorBody(found);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement Parse(string shape)
    {
        using var document = JsonDocument.Parse(shape);
        return document.RootElement.Clone();
    }

    private static string? Walk(JsonElement root, JsonElement nodes, bool ignoreCase)
    {
        var pending = new Queue<(JsonElement Value, int Node, string Path)>();
        pending.Enqueue((root, 0, ""));
        while (pending.TryDequeue(out var next))
        {
            if (next.Node < 0) continue;
            var node = nodes[next.Node];
            var found = node.ValueKind == JsonValueKind.Array
                ? Elements(next.Value, node, next.Path, pending)
                : Members(next.Value, node, next.Path, ignoreCase, pending);
            if (found is not null) return found;
        }

        return null;
    }

    private static string? Members(
        JsonElement value, JsonElement node, string path, bool ignoreCase,
        Queue<(JsonElement, int, string)> pending)
    {
        if (value.ValueKind != JsonValueKind.Object) return null;
        foreach (var member in node.EnumerateObject())
        {
            var flags = member.Value[0].GetInt32();
            var at = Under(path, member.Name);
            if (TryFind(value, member.Name, ignoreCase, out var sent))
            {
                if (Hold(sent, flags, member.Value[1].GetInt32(), at, pending) is { } refused) return refused;
            }
            else if ((flags & Present) != 0) return at + " is required";
        }

        return null;
    }

    private static string? Elements(
        JsonElement value, JsonElement node, string path, Queue<(JsonElement, int, string)> pending)
    {
        var flags = node[0].GetInt32();
        var child = node[1].GetInt32();
        if (value.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var element in value.EnumerateArray())
                if (Hold(element, flags, child, path + "[" + index++ + "]", pending) is { } refused)
                    return refused;
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in value.EnumerateObject())
                if (Hold(entry.Value, flags, child, Under(path, McpArgs.Echo(entry.Name)), pending) is { } refused)
                    return refused;
        }

        return null;
    }

    private static string? Hold(
        JsonElement value, int flags, int child, string path, Queue<(JsonElement, int, string)> pending)
    {
        if (value.ValueKind == JsonValueKind.Null) return (flags & NotNull) != 0 ? path + " must not be null" : null;
        pending.Enqueue((value, child, path));
        return null;
    }

    private static string Under(string path, string name) => path.Length == 0 ? name : path + "." + name;

    private static bool TryFind(JsonElement value, string name, bool ignoreCase, out JsonElement found)
    {
        if (value.TryGetProperty(name, out found)) return true;
        if (!ignoreCase) return false;
        foreach (var member in value.EnumerateObject())
        {
            if (!string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            found = member.Value;
            return true;
        }

        return false;
    }
}
