using System.Text.Json;

namespace Neemle.ApiLite;

internal static class McpEventsStreamFrames
{
    internal static ReadOnlyMemory<byte> Active(string id, string cursor, bool truncated, TimeSpan heartbeat) =>
        Notification(id, "active", writer =>
        {
            writer.WriteString("cursor", cursor);
            writer.WriteBoolean("truncated", truncated);
            writer.WriteNumber("heartbeatMs", (int)heartbeat.TotalMilliseconds);
        });

    internal static ReadOnlyMemory<byte> Event(string id, string name, McpEventOccurrence occurrence) =>
        Notification(id, "event", writer =>
        {
            McpEventsPollAnswer.Occurrence(writer, McpEventText.Render(name), occurrence);
            writer.WriteString("cursor", occurrence.Cursor);
        });

    internal static ReadOnlyMemory<byte> Heartbeat(string id, string cursor) =>
        Notification(id, "heartbeat", writer => writer.WriteString("cursor", cursor));

    internal static ReadOnlyMemory<byte> Failed(string id) =>
        Notification(id, "error", writer => Error(
            writer, new McpEventsStreamEnd(McpEventsPollAnswer.InternalError, "Internal error")));

    internal static ReadOnlyMemory<byte> Terminated(string id, McpEventsStreamEnd end) =>
        Notification(id, "terminated", writer => Error(writer, end));

    private static void Error(Utf8JsonWriter writer, McpEventsStreamEnd end)
    {
        writer.WriteStartObject("error");
        McpEventsPollAnswer.Members(writer, end.Code, end.Message, end.Data);
        writer.WriteEndObject();
    }

    private static ReadOnlyMemory<byte> Notification(string id, string kind, Action<Utf8JsonWriter> members) =>
        McpListenFrames.Message(writer =>
        {
            writer.WriteString("method", "notifications/events/" + kind);
            writer.WriteStartObject("params");
            McpListenFrames.WriteMeta(writer, id);
            members(writer);
            writer.WriteEndObject();
        });
}
