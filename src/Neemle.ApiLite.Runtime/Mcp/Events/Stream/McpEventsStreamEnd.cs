using System.Text.Json;

namespace Neemle.ApiLite;

internal sealed record McpEventsStreamEnd(int Code, string Message, Action<Utf8JsonWriter>? Data = null)
{
    private const string Unsupported = nameof(McpEventsPollAnswer.Unsupported);

    internal static McpEventsStreamEnd Removed { get; } = new(
        McpEventsPollAnswer.NotFound, McpEventsPollAnswer.NotFoundText, writer => writer.WriteString("kind", "event"));

    internal static McpEventsStreamEnd Revoked { get; } = new(
        McpEventsPollAnswer.Forbidden, McpEventsPollAnswer.ForbiddenText,
        writer => writer.WriteString("reason", "Access revoked"));

    internal static McpEventsStreamEnd Failed { get; } =
        new(McpEventsPollAnswer.InternalError, McpEventsPollAnswer.InternalText);

    internal static McpEventsStreamEnd NoPush { get; } = new(
        McpEventsPollAnswer.Unsupported, Unsupported,
        writer => McpEventsPollAnswer.DeliveryMode(writer, "push"));

    internal static McpEventsStreamEnd SchemaChanged(string feature) => new(
        McpEventsPollAnswer.Unsupported, Unsupported, writer =>
        {
            writer.WriteString("feature", feature);
            writer.WriteString("reason", "schema_changed");
        });

    internal static McpEventsStreamEnd Refused(string message) => new(McpEventsPollAnswer.InvalidParams, message);
}
