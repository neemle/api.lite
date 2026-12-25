using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Neemle.ApiLite;

// The list-mode tool error of an MCP body refusal (APIL-129): the envelope the host's wire built, with every collected
// error added. It rewrites the envelope rather than asking a new member of the wire, so a host that binds its own
// ApiLiteMcpWire keeps working.
public static class McpValidationEnvelope
{
    // The envelope's own properties first, then errors [{field,code,message}] and, when the sink dropped one,
    // truncated. An envelope that is not a JSON object is the host's own and is returned as it is. The writer escapes
    // each text and writes a lone surrogate as U+FFFD.
    public static string WithErrors(string envelope, ValidationErrorSink sink) => WithErrors(envelope, sink, default);

    // The same for a tool that reads members under other argument names: each row of renamed is a member's name in a
    // validator error, then its argument names, and field gives the one the client sent in arguments.
    public static string WithErrors(
        string envelope, ValidationErrorSink sink, JsonElement arguments, params string[][] renamed)
    {
        System.ArgumentNullException.ThrowIfNull(envelope);
        System.ArgumentNullException.ThrowIfNull(sink);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(envelope);
        }
        catch (JsonException)
        {
            return envelope;
        }

        using (document)
        {
            return document.RootElement.ValueKind == JsonValueKind.Object
                ? Rewritten(document.RootElement, sink, arguments, renamed)
                : envelope;
        }
    }

    private static string Rewritten(
        JsonElement envelope, ValidationErrorSink sink, JsonElement arguments, string[][] renamed)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var property in envelope.EnumerateObject())
            {
                // The two names written here are not copied, so a host's own wire cannot make one appear twice.
                if (!property.NameEquals("errors") && !property.NameEquals("truncated") && !property.NameEquals("kind"))
                    property.WriteTo(writer);
            }
            writer.WriteStartArray("errors");
            foreach (var error in sink.Errors)
            {
                writer.WriteStartObject();
                writer.WriteString("field", Named(error.Field, arguments, renamed));
                writer.WriteString("code", error.Code);
                writer.WritePropertyName("message");
                writer.WriteRawValue("\"" + error.Message + "\"", skipInputValidation: true);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            if (sink.Truncated) writer.WriteBoolean("truncated", true);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    // The path with its first name replaced by the argument name of that member.
    private static string Named(string field, JsonElement arguments, string[][] renamed)
    {
        var end = field.AsSpan().IndexOfAny('.', '[');
        var first = end < 0 ? field : field[..end];
        var row = System.Array.Find(renamed, row => string.Equals(row[0], first, System.StringComparison.Ordinal));
        return row is null ? field : Sent(arguments, row) + field[first.Length..];
    }

    // As the wrapper reads them: the first name sent with a value, else the first sent at all, else the first listed.
    private static string Sent(JsonElement arguments, string[] row)
    {
        string? present = null;
        for (var i = 1; i < row.Length; i++)
        {
            if (!McpScalarReads.Member(arguments, row[i], out var value)) continue;
            if (value.ValueKind != JsonValueKind.Null) return row[i];
            present ??= row[i];
        }

        return present ?? row[System.Math.Min(1, row.Length - 1)];
    }
}
