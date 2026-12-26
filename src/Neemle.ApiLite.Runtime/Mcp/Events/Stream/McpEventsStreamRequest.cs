using System.Text.Json;

namespace Neemle.ApiLite;

internal sealed record McpEventsStreamRequest(McpEventsPollRequest Read, long? HeartbeatMs)
{
    private const string Heartbeat = "heartbeatMs";

    internal static McpEventsStreamRequest Parse(JsonElement root)
    {
        var read = McpEventsPollRequest.Parse(root, paged: false);
        return new(read with { Arguments = read.Arguments.Clone() }, Asked(root.GetProperty("params")));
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
