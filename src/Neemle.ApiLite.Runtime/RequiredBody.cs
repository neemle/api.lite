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

    // FindAsync and FindAllAsync for a request body that is already bytes: UTF-8, as a body whose content type declares
    // no charset is read. FindMessage gives the text of the first such member, not the answer FindAsync makes of it.
    public static string? FindMessage(
        byte[] utf8, string shape, bool ignoreCase, int maxDepth = 0, JsonNamingPolicy? naming = null)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        var found = Search(RequestBody.Utf8Text(utf8), shape, new Spelling(ignoreCase, naming), maxDepth, 1);
        return found.Count == 0 ? null : found[0].Message;
    }

    public static IReadOnlyList<ValidationError> FindAll(
        byte[] utf8, string shape, bool ignoreCase, int maxDepth = 0, JsonNamingPolicy? naming = null)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        return Search(
            RequestBody.Utf8Text(utf8), shape, new Spelling(ignoreCase, naming), maxDepth, ValidationErrorSink.Cap + 1);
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

    private static async Task<IReadOnlyList<ValidationError>> SearchAsync(
        HttpRequest request, string shape, Spelling spelling, int maxDepth, int limit)
    {
        var sent = await RequestBody.BufferAsync(request);
        RequestBody.TryCharset(request.ContentType, lenient: true, out var charset);
        return Search(RequestBody.Utf8Text(sent, charset), shape, spelling, maxDepth, limit);
    }

    // The one walk behind all four: it goes no further than the entries asked for, and finds nothing in bytes that are
    // no text.
    private static IReadOnlyList<ValidationError> Search(
        byte[]? utf8, string shape, Spelling spelling, int maxDepth, int limit)
    {
        if (utf8 is null) return [];
        try
        {
            using var document = JsonDocument.Parse(utf8, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = maxDepth,
            });
            if (!JsonText.IsWellFormed(document.RootElement)) return [];
            using var nodes = JsonDocument.Parse(shape);
            var found = Walk(document.RootElement, nodes.RootElement, spelling);
            return [.. found.Take(limit)];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // A value waiting to be looked into, with its node of the shape. Each: Value is a list or a dictionary whose
    // elements are what waits, as one entry however many they are.
    private readonly record struct Waiting(JsonElement Value, int Node, string Path, bool Each);

    // An element of a list or a value of a dictionary, with what its path is made of: most of them need none.
    private readonly record struct Item(JsonElement Value, int Index, JsonProperty Entry)
    {
        public string At(string path) =>
            Index < 0 ? Under(path, McpArgs.Echo(Entry.Name)) : path + "[" + Index + "]";
    }

    // What one walk goes by and what it still has to look into.
    private readonly record struct Walking(JsonElement Nodes, Spelling Spelling, Queue<Waiting> Pending);

    // Read lazily: the walk goes no further than the entries that are taken. The body is walked level by level.
    private static IEnumerable<ValidationError> Walk(JsonElement root, JsonElement nodes, Spelling spelling)
    {
        var walk = new Walking(nodes, spelling, new Queue<Waiting>());
        walk.Pending.Enqueue(new Waiting(root, 0, "", false));
        while (walk.Pending.TryDequeue(out var next))
        {
            var found = next.Each ? Turns(next, walk) : Look(next.Value, next.Node, next.Path, walk);
            foreach (var error in found) yield return error;
        }
    }

    // The elements of a list or dictionary that are looked into, each in its turn and only then given a path.
    private static IEnumerable<ValidationError> Turns(Waiting held, Walking walk)
    {
        foreach (var item in Items(held.Value))
        {
            if (!Looks(item.Value, held.Node, walk.Nodes)) continue;
            foreach (var error in Look(item.Value, held.Node, item.At(held.Path), walk)) yield return error;
        }
    }

    private static IEnumerable<ValidationError> Look(JsonElement value, int index, string path, Walking walk)
    {
        var node = walk.Nodes[index];
        return node.ValueKind == JsonValueKind.Array
            ? Elements(value, node, path, walk)
            : Members(value, node, path, walk);
    }

    private static IEnumerable<ValidationError> Members(JsonElement value, JsonElement node, string path, Walking walk)
    {
        if (value.ValueKind != JsonValueKind.Object) yield break;
        var naming = walk.Spelling.Naming;
        foreach (var member in node.EnumerateObject())
        {
            var flags = member.Value[0].GetInt32();
            var spelt = naming is null || member.Value.GetArrayLength() > 2
                ? member.Name
                : naming.ConvertName(member.Name);
            if (TryFind(value, spelt, walk.Spelling.IgnoreCase, out var sent))
            {
                if (Hold(sent, member.Value, path, spelt, walk) is { } refused) yield return refused;
            }
            else if ((flags & Present) != 0)
            {
                var at = Under(path, spelt);
                yield return new ValidationError(at, Code, at + " is required");
            }
        }
    }

    // The nulls are told at once; the elements that are looked into wait in the queue as one entry.
    private static IEnumerable<ValidationError> Elements(
        JsonElement value, JsonElement node, string path, Walking walk)
    {
        var flags = node[0].GetInt32();
        var child = node[1].GetInt32();
        var waits = false;
        foreach (var item in Items(value))
        {
            if (item.Value.ValueKind != JsonValueKind.Null) waits |= Looks(item.Value, child, walk.Nodes);
            else if ((flags & NotNull) != 0) yield return NullRefused(item.At(path));
        }

        if (waits) walk.Pending.Enqueue(new Waiting(value, child, path, true));
    }

    private static IEnumerable<Item> Items(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var element in value.EnumerateArray()) yield return new Item(element, index++, default);
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in value.EnumerateObject()) yield return new Item(entry.Value, -1, entry);
        }
    }

    // A member that was sent is given a path only where one is used: a null its type has no place for, or a value the
    // walk looks into. The rule is the member's [flags, child] of the shape.
    private static ValidationError? Hold(JsonElement value, JsonElement rule, string path, string name, Walking walk)
    {
        if (value.ValueKind == JsonValueKind.Null)
            return (rule[0].GetInt32() & NotNull) != 0 ? NullRefused(Under(path, name)) : null;
        var child = rule[1].GetInt32();
        if (Looks(value, child, walk.Nodes))
            walk.Pending.Enqueue(new Waiting(value, child, Under(path, name), false));
        return null;
    }

    // What the walk looks into: an object, as the members of one or as a dictionary, and an array where a list is
    // expected. Nothing else is queued.
    private static bool Looks(JsonElement value, int child, JsonElement nodes) =>
        child >= 0 && value.ValueKind switch
        {
            JsonValueKind.Object => true,
            JsonValueKind.Array => nodes[child].ValueKind == JsonValueKind.Array,
            _ => false,
        };

    private static ValidationError NullRefused(string path) => new(path, Code, path + " must not be null");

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
