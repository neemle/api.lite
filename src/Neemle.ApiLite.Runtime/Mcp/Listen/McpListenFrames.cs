using System.Buffers;
using System.Text.Json;

namespace Neemle.ApiLite;

internal static class McpListenFrames
{
    private const string SubscriptionIdKey = "io.modelcontextprotocol/subscriptionId";

    internal static ReadOnlyMemory<byte> Acknowledged(
        string id, bool toolsListChanged, bool eventsListChanged) => Message(writer =>
    {
        writer.WriteString("method", "notifications/subscriptions/acknowledged");
        writer.WriteStartObject("params");
        WriteMeta(writer, id);
        writer.WriteStartObject("notifications");
        if (toolsListChanged) writer.WriteBoolean("toolsListChanged", true);
        if (eventsListChanged) writer.WriteBoolean("eventsListChanged", true);
        writer.WriteEndObject();
        writer.WriteEndObject();
    });

    internal static ReadOnlyMemory<byte> ToolsListChanged(string id) =>
        ListChanged(id, "notifications/tools/list_changed");

    internal static ReadOnlyMemory<byte> EventsListChanged(string id) =>
        ListChanged(id, "notifications/events/list_changed");

    // The notification carries the subscription and nothing of what changed: the caller lists again.
    private static ReadOnlyMemory<byte> ListChanged(string id, string method) => Message(writer =>
    {
        writer.WriteString("method", method);
        writer.WriteStartObject("params");
        WriteMeta(writer, id);
        writer.WriteEndObject();
    });

    internal static ReadOnlyMemory<byte> Completed(string id) => Message(writer =>
    {
        writer.WritePropertyName("id");
        writer.WriteRawValue(id);
        writer.WriteStartObject("result");
        writer.WriteString(McpModernToolsCall.ResultType, McpModernToolsCall.Complete);
        WriteMeta(writer, id);
        writer.WriteEndObject();
    });

    internal static ReadOnlyMemory<byte> Message(Action<Utf8JsonWriter> members)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            members(writer);
            writer.WriteEndObject();
        }

        return buffer.WrittenMemory;
    }

    internal static void WriteMeta(Utf8JsonWriter writer, string id)
    {
        writer.WriteStartObject("_meta");
        writer.WritePropertyName(SubscriptionIdKey);
        writer.WriteRawValue(id);
        writer.WriteEndObject();
    }
}
