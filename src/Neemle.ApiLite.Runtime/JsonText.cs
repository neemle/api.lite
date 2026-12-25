using System.Text.Json;

namespace Neemle.ApiLite;

// A JsonDocument decodes a string only when it is read, so text that is not valid (a lone surrogate escape, bytes that
// are not UTF-8) parses and then throws InvalidOperationException from the first GetString or Name, in whatever code
// happens to read it. IsWellFormed reads every string and member name once, so a request reader can refuse the whole
// document up front, as it refuses text that does not parse.
internal static class JsonText
{
    internal const string SentTwice = "The request body sends a member twice.";

    internal const string NotValidText = "The request body holds text that is not valid.";

    internal const string NotFinite = "The request body holds a number that is not finite.";

    // The walk keeps one frame per open array or object, each holding its enumerator and nothing of its siblings, so
    // its traversal state is as large as the depth of the document, never as wide, and a depth that a caller allowed by
    // parsing with a larger MaxDepth than the default 64 costs no call-stack depth. Each string and member name is
    // decoded once into a transient string that is dropped at once: allocation grows with the total decoded text and
    // the peak with the largest single token. A document is read in order, so the first bad string ends the walk.
    internal static bool IsWellFormed(JsonElement element)
    {
        var frames = new List<Frame>();
        try
        {
            Enter(element, frames);
            while (frames.Count > 0)
            {
                var top = frames[^1];
                if (top.Next(out var child))
                {
                    frames[^1] = top;
                    Enter(child, frames);
                }
                else frames.RemoveAt(frames.Count - 1);
            }

            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    internal static string? Fault(ReadOnlySpan<byte> utf8)
    {
        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { MaxDepth = int.MaxValue });
        var open = new Stack<HashSet<string>>();
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    open.Push(new HashSet<string>(StringComparer.Ordinal));
                    break;
                case JsonTokenType.EndObject:
                    open.Pop();
                    break;
                case JsonTokenType.PropertyName when !open.Peek().Add(Decoded(ref reader)):
                    return SentTwice;
                case JsonTokenType.String when reader.ValueIsEscaped:
                    _ = Decoded(ref reader);
                    break;
                case JsonTokenType.Number when !(reader.TryGetDouble(out var number) && double.IsFinite(number)):
                    return NotFinite;
            }
        }

        return null;
    }

    private static string Decoded(ref Utf8JsonReader reader)
    {
        try
        {
            return reader.GetString()!;
        }
        catch (InvalidOperationException failure)
        {
            throw new JsonException(NotValidText, failure);
        }
    }

    private static void Enter(JsonElement element, List<Frame> frames)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                _ = element.GetString();
                break;
            case JsonValueKind.Array:
            case JsonValueKind.Object:
                frames.Add(new Frame(element));
                break;
        }
    }

    // The place the walk has reached in one array or object. Next reads a member's name as it steps to the member.
    private struct Frame
    {
        private readonly bool isObject;
        private JsonElement.ArrayEnumerator items;
        private JsonElement.ObjectEnumerator members;

        internal Frame(JsonElement container)
        {
            isObject = container.ValueKind == JsonValueKind.Object;
            items = isObject ? default : container.EnumerateArray();
            members = isObject ? container.EnumerateObject() : default;
        }

        internal bool Next(out JsonElement child)
        {
            child = default;
            if (!isObject)
            {
                if (!items.MoveNext()) return false;
                child = items.Current;
                return true;
            }

            if (!members.MoveNext()) return false;
            var member = members.Current;
            _ = member.Name;
            child = member.Value;
            return true;
        }
    }
}
