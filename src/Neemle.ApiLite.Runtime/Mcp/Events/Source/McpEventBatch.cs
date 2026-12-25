namespace Neemle.ApiLite;

/// <summary>
/// The answer to a read. Truncated says that occurrences after the given cursor are no longer held; HasMore says that
/// a read with the answered cursor has more to give now.
/// </summary>
public sealed record McpEventBatch(
    IReadOnlyList<McpEventOccurrence> Events, string Cursor, bool Truncated, bool HasMore);
