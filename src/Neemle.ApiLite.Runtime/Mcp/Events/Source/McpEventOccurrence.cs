using System.Text.Json;

namespace Neemle.ApiLite;

/// <summary>One occurrence, with the cursor that reads what follows it.</summary>
public sealed record McpEventOccurrence(
    string EventId, string Name, DateTimeOffset Timestamp, JsonElement Data, string Cursor);
