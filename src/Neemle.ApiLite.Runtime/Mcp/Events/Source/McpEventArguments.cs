using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Neemle.ApiLite;

internal static class McpEventArguments
{
    internal static string Key(JsonElement? arguments, int maxBytes, int maxDepth)
    {
        if (Present(arguments) is not { } value) return "{}";
        if (JsonMarshal.GetRawUtf8Value(value).Length > maxBytes) throw Refused($"is over {maxBytes} bytes");
        if (!FitsDepth(value, maxDepth)) throw Refused($"is nested over {maxDepth} levels");
        if (!JsonText.IsWellFormed(value)) throw Refused("is not well-formed text");
        return Canonical(value);
    }

    internal static JsonElement? Present(JsonElement? arguments) => arguments switch
    {
        null or { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => null,
        { ValueKind: JsonValueKind.Object } value => value,
        _ => throw Refused("is not an object"),
    };

    internal static bool FitsDepth(JsonElement element, int levels) => element.ValueKind switch
    {
        JsonValueKind.Object => levels > 0 && element.EnumerateObject().All(x => FitsDepth(x.Value, levels - 1)),
        JsonValueKind.Array => levels > 0 && element.EnumerateArray().All(x => FitsDepth(x, levels - 1)),
        _ => true,
    };

    private static McpEventRefusedException Refused(string reason) =>
        new("arguments", $"Invalid params: arguments {reason}");

    private static string Canonical(JsonElement value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) Write(writer, value);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void Write(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                Members(writer, value);
                break;
            case JsonValueKind.Array:
                Items(writer, value);
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(value.GetString());
                break;
            default:
                writer.WriteRawValue(JsonMarshal.GetRawUtf8Value(value));
                break;
        }
    }

    private static void Members(Utf8JsonWriter writer, JsonElement value)
    {
        writer.WriteStartObject();
        string? previous = null;
        foreach (var member in value.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            if (member.Name == previous) throw Refused("holds a member name twice");
            previous = member.Name;
            writer.WritePropertyName(previous);
            Write(writer, member.Value);
        }

        writer.WriteEndObject();
    }

    private static void Items(Utf8JsonWriter writer, JsonElement value)
    {
        writer.WriteStartArray();
        foreach (var item in value.EnumerateArray()) Write(writer, item);
        writer.WriteEndArray();
    }
}
