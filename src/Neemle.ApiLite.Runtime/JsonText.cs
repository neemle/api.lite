using System.Text.Json;

namespace Neemle.ApiLite;

// A JsonDocument decodes a string only when it is read, so text that is not valid (a lone surrogate escape, bytes that
// are not UTF-8) parses and then throws InvalidOperationException from the first GetString or Name, in whatever code
// happens to read it. IsWellFormed reads every string and member name once, so a request reader can refuse the whole
// document up front, as it refuses text that does not parse.
internal static class JsonText
{
    // The walk keeps its own stack of the elements still to read, so how deep a document is nested (a caller may have
    // parsed one with a larger MaxDepth than the default 64) never costs call-stack depth.
    internal static bool IsWellFormed(JsonElement element)
    {
        var pending = new Stack<JsonElement>();
        pending.Push(element);
        try
        {
            while (pending.Count > 0) Read(pending.Pop(), pending);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static void Read(JsonElement element, Stack<JsonElement> pending)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                _ = element.GetString();
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) pending.Push(item);
                break;
            case JsonValueKind.Object:
                foreach (var member in element.EnumerateObject())
                {
                    _ = member.Name;
                    pending.Push(member.Value);
                }

                break;
        }
    }
}
