namespace Neemle.ApiLite;

internal sealed record McpEventsStreamBatch(
    string Cursor, bool Truncated, bool HasMore, IReadOnlyList<(ReadOnlyMemory<byte> Frame, string Cursor)> Events);
