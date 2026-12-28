using System.Text.Json;

namespace Neemle.ApiLite;

internal sealed record McpEventsStreamEnd(int Code, string Message, Action<Utf8JsonWriter>? Data = null)
{
    internal static McpEventsStreamEnd Removed { get; } = new(
        McpEventsPollAnswer.NotFound, McpEventsPollAnswer.NotFoundText, writer => writer.WriteString("kind", "event"));

    internal static McpEventsStreamEnd Revoked { get; } = new(
        McpEventsPollAnswer.Forbidden, ApiHelpers.ForbiddenText,
        writer => writer.WriteString("reason", "Access revoked"));

    internal static McpEventsStreamEnd Failed { get; } =
        new(McpEventsPollAnswer.InternalError, McpEventsPollAnswer.InternalText);

    internal static McpEventsStreamEnd NoPush { get; } = NoDelivery("push");

    internal static McpEventsStreamEnd NoWebhook { get; } = NoDelivery("webhook");

    // What a change of the subscribed type ends a subscription with, or null; missing is the end of a type that no
    // longer offers the delivery.
    internal static McpEventsStreamEnd? Changed(
        McpEventType? current, string inputSchema, string payloadSchema, McpEventDelivery delivery,
        McpEventsStreamEnd missing)
    {
        if (current is null) return Removed;
        if (!string.Equals(current.InputSchema, inputSchema, StringComparison.Ordinal))
            return SchemaChanged("inputSchema");
        if (!string.Equals(current.PayloadSchema, payloadSchema, StringComparison.Ordinal))
            return SchemaChanged("payloadSchema");
        return current.Delivery.HasFlag(delivery) ? null : missing;
    }

    internal static McpEventsStreamEnd NoDelivery(string mode) => new(
        McpEventsPollAnswer.Unsupported, McpEventsPollAnswer.UnsupportedText, writer =>
        {
            writer.WriteString("feature", "deliveryMode");
            writer.WriteString("value", mode);
        });

    internal static McpEventsStreamEnd SchemaChanged(string feature) => new(
        McpEventsPollAnswer.Unsupported, McpEventsPollAnswer.UnsupportedText, writer =>
        {
            writer.WriteString("feature", feature);
            writer.WriteString("reason", "schema_changed");
        });

    internal static McpEventsStreamEnd Refused(string message) => new(McpEventsPollAnswer.InvalidParams, message);
}
