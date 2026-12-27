using System.Text.Json;

namespace Neemle.ApiLite;

// The bodies of the messages of a delivery, each written once: the bytes that are signed are the bytes that are sent.
internal static class McpWebhookMessages
{
    internal static byte[] Event(string name, McpEventOccurrence occurrence)
    {
        ArgumentNullException.ThrowIfNull(occurrence.Cursor);
        return Body(writer =>
        {
            McpEventsPollAnswer.Occurrence(writer, McpEventText.Render(name), occurrence);
            writer.WriteString("cursor", occurrence.Cursor);
        });
    }

    internal static byte[] Gap(string cursor) => Body(writer =>
    {
        writer.WriteString("type", "gap");
        writer.WriteString("cursor", cursor);
    });

    internal static byte[] Terminated(McpEventsStreamEnd end) => Body(writer =>
    {
        writer.WriteString("type", "terminated");
        writer.WriteStartObject("error");
        McpEventsPollAnswer.Members(writer, end.Code, end.Message, end.Data);
        writer.WriteEndObject();
    });

    private static byte[] Body(Action<Utf8JsonWriter> members)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            members(writer);
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }
}
