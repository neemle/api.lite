using System.Text.Json;

namespace Neemle.ApiLite;

internal sealed record McpEventsStreamRequest(McpEventsPollRequest Read, long? HeartbeatMs)
{
    private const string Heartbeat = "heartbeatMs";

    internal static McpEventsStreamRequest Parse(JsonElement root)
    {
        var found = McpEventsPollRequest.Params(root);
        var name = McpEventsPollRequest.Named(root) ?? throw McpEventRefusedException.Invalid("name");
        var read = new McpEventsPollRequest(
            name, McpEventsPollRequest.Given(found).Clone(), McpEventsPollRequest.From(found), null,
            McpEventsPollRequest.Whole(found, "maxAgeMs"));
        return new(read, Asked(found));
    }

    internal TimeSpan Granted(McpOptions options) => TimeSpan.FromMilliseconds(Math.Min(
        Math.Max(HeartbeatMs ?? options.EventHeartbeatMs, options.EventHeartbeatMinMs),
        options.EventHeartbeatMaxMs));

    private static long? Asked(JsonElement parameters)
    {
        if (McpEventsPollRequest.Member(parameters, Heartbeat) is not { } value) return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number
            : throw McpEventRefusedException.Invalid(Heartbeat);
    }
}
