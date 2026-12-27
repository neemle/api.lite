using System.Text.Json;

namespace Neemle.ApiLite;

internal sealed record McpEventRingEntry(
    string EventId, string Name, DateTimeOffset Timestamp, JsonElement Data, string Arguments)
{
    internal long Position { get; init; }
}
