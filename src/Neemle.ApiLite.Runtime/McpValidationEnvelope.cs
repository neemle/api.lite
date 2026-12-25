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
    public static string WithErrors(string envelope, ValidationErrorSink sink)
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
                ? Rewritten(document.RootElement, sink)
                : envelope;
        }
    }

    private static string Rewritten(JsonElement envelope, ValidationErrorSink sink)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var property in envelope.EnumerateObject()) property.WriteTo(writer);
            writer.WriteStartArray("errors");
            foreach (var error in sink.Errors)
            {
                writer.WriteStartObject();
                writer.WriteString("field", error.Field);
                writer.WriteString("code", error.Code);
                writer.WriteString("message", error.Message);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            if (sink.Truncated) writer.WriteBoolean("truncated", true);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
