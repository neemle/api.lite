using System.Text.Json;

namespace Neemle.ApiLite;

// A JsonDocument decodes a string only when it is read, so text that is not valid (a lone surrogate escape, bytes that
// are not UTF-8) parses and then throws InvalidOperationException from the first GetString or Name, in whatever code
// happens to read it. IsWellFormed reads every string and member name once, so a request reader can refuse the whole
// document up front, as it refuses text that does not parse.
internal static class JsonText
{
    internal static bool IsWellFormed(JsonElement element)
    {
        try
        {
            Walk(element);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static void Walk(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                _ = element.GetString();
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) Walk(item);
                break;
            case JsonValueKind.Object:
                foreach (var member in element.EnumerateObject())
                {
                    _ = member.Name;
                    Walk(member.Value);
                }

                break;
        }
    }
}
