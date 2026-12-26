using System.ComponentModel;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

// The required members a request body leaves out, or sends as null where its type has none: the first as the answer the
// endpoint gives, and in list mode (ApiLiteValidationErrors=list) every one as an entry of errors. A body the walk
// cannot read is the codec's to refuse.
[EditorBrowsable(EditorBrowsableState.Never)]
public static class RequiredBody
{
    private const int Present = 1;
    private const int NotNull = 2;

    // The code of an entry, the one [Required] answers with.
    private const string Code = "required";

    // How the body's member names are matched with those of the shape.
    private readonly record struct Spelling(bool IgnoreCase, JsonNamingPolicy? Naming);

    public static async Task<string?> FindAsync(
        HttpRequest request, string shape, bool ignoreCase, int maxDepth = 0, JsonNamingPolicy? naming = null)
    {
        var found = await SearchAsync(request, shape, new Spelling(ignoreCase, naming), maxDepth, 1);
        return found.Count == 0 ? null : ValidationResponse.ErrorBody(found[0].Message);
    }

    // A field a rule of the type has already reported keeps the rule's entry: the rule says why in its own words.
    public static void AddTo(ValidationErrorSink sink, string field, string message)
    {
        ArgumentNullException.ThrowIfNull(sink);
        if (sink.Errors.All(known => !string.Equals(known.Field, field, StringComparison.Ordinal)))
            sink.Add(field, Code, message);
    }

    public static void AddTo(ValidationErrorSink sink, IReadOnlyList<ValidationError> missing)
    {
        ArgumentNullException.ThrowIfNull(missing);
        foreach (var error in missing) AddTo(sink, error.Field, error.Message);
    }

    // The list-mode answer for a body no validator collects from, or one that cannot be read; null when nothing is
    // missing.
    public static string? ListBody(IReadOnlyList<ValidationError> missing)
    {
        ArgumentNullException.ThrowIfNull(missing);
        if (missing.Count == 0) return null;
        var sink = new ValidationErrorSink();
        AddTo(sink, missing);
        return ValidationResponse.ErrorsBody(sink);
    }

    // Every such member, one more than a sink holds at most, so that a longer list is told as truncated.
    public static Task<IReadOnlyList<ValidationError>> FindAllAsync(
        HttpRequest request, string shape, bool ignoreCase, int maxDepth = 0, JsonNamingPolicy? naming = null) =>
        SearchAsync(request, shape, new Spelling(ignoreCase, naming), maxDepth, ValidationErrorSink.Cap + 1);

    // The one walk behind both: it goes no further than the entries asked for.
    private static async Task<IReadOnlyList<ValidationError>> SearchAsync(
        HttpRequest request, string shape, Spelling spelling, int maxDepth, int limit)
    {
        var sent = await RequestBody.BufferAsync(request);
        RequestBody.TryCharset(request.ContentType, lenient: true, out var charset);
        if (RequestBody.Utf8Text(sent, charset) is not { } utf8) return [];
        try
        {
            using var document = JsonDocument.Parse(utf8, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = maxDepth,
            });
            if (!JsonText.IsWellFormed(document.RootElement)) return [];
            using var nodes = JsonDocument.Parse(shape);
            var found = Walk(document.RootElement, nodes.RootElement, spelling.IgnoreCase, spelling.Naming);
            return [.. found.Take(limit)];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // Read lazily: the walk goes no further than the entries that are taken.
    private static IEnumerable<ValidationError> Walk(
        JsonElement root, JsonElement nodes, bool ignoreCase, JsonNamingPolicy? naming)
    {
        var pending = new Queue<(JsonElement Value, int Node, string Path)>();
        pending.Enqueue((root, 0, ""));
        while (pending.TryDequeue(out var next))
        {
            if (next.Node < 0) continue;
            var node = nodes[next.Node];
            var found = node.ValueKind == JsonValueKind.Array
                ? Elements(next.Value, node, next.Path, pending)
                : Members(next.Value, node, next.Path, ignoreCase, naming, pending);
            foreach (var error in found) yield return error;
        }
    }

    private static IEnumerable<ValidationError> Members(
        JsonElement value, JsonElement node, string path, bool ignoreCase, JsonNamingPolicy? naming,
        Queue<(JsonElement, int, string)> pending)
    {
        if (value.ValueKind != JsonValueKind.Object) yield break;
        foreach (var member in node.EnumerateObject())
        {
            var flags = member.Value[0].GetInt32();
            var spelt = naming is null || member.Value.GetArrayLength() > 2
                ? member.Name
                : naming.ConvertName(member.Name);
            var at = Under(path, spelt);
            if (TryFind(value, spelt, ignoreCase, out var sent))
            {
                if (Hold(sent, flags, member.Value[1].GetInt32(), at, pending) is { } refused) yield return refused;
            }
            else if ((flags & Present) != 0) yield return new ValidationError(at, Code, at + " is required");
        }
    }

    private static IEnumerable<ValidationError> Elements(
        JsonElement value, JsonElement node, string path, Queue<(JsonElement, int, string)> pending)
    {
        var flags = node[0].GetInt32();
        var child = node[1].GetInt32();
        if (value.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var element in value.EnumerateArray())
                if (Hold(element, flags, child, path + "[" + index++ + "]", pending) is { } refused)
                    yield return refused;
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in value.EnumerateObject())
                if (Hold(entry.Value, flags, child, Under(path, McpArgs.Echo(entry.Name)), pending) is { } refused)
                    yield return refused;
        }
    }

    private static ValidationError? Hold(
        JsonElement value, int flags, int child, string path, Queue<(JsonElement, int, string)> pending)
    {
        if (value.ValueKind == JsonValueKind.Null)
            return (flags & NotNull) != 0 ? new ValidationError(path, Code, path + " must not be null") : null;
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
