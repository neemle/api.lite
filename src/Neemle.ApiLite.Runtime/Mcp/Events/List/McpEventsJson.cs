using System.Text;
using System.Text.Json;

namespace Neemle.ApiLite;

internal static class McpEventsJson
{
    internal static string Render(IReadOnlyList<McpEventType> types)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString(McpModernToolsCall.ResultType, McpModernToolsCall.Complete);
            writer.WriteStartArray("events");
            foreach (var type in types) Write(writer, type);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void Write(Utf8JsonWriter writer, McpEventType type)
    {
        writer.WriteStartObject();
        writer.WriteString("name", McpEventText.Render(type.Name));
        writer.WriteString("description", McpEventText.Render(type.Description));
        writer.WriteStartArray("delivery");
        foreach (var mode in McpEventDeliveries.Names(type.Delivery)) writer.WriteStringValue(mode);
        writer.WriteEndArray();
        writer.WritePropertyName("inputSchema");
        writer.WriteRawValue(type.InputSchema);
        writer.WritePropertyName("payloadSchema");
        writer.WriteRawValue(type.PayloadSchema);
        writer.WriteEndObject();
    }
}
