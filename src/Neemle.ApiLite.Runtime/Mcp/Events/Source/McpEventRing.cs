namespace Neemle.ApiLite;

internal sealed class McpEventRing(long start)
{
    private readonly Queue<McpEventRingEntry> entries = new();

    private DateTimeOffset latest;

    internal long Head { get; private set; } = start;

    // The caller holds the source's lock and has read now under it.
    internal McpEventRingEntry Add(McpEventRingEntry draft, DateTimeOffset now, int capacity)
    {
        if (now > latest) latest = now;
        var entry = draft with { Position = ++Head, Timestamp = latest };
        entries.Enqueue(entry);
        if (entries.Count > capacity) entries.Dequeue();
        return entry;
    }

    internal bool Lost(long after) => after < Head - entries.Count;

    internal List<McpEventRingEntry> After(long position, Func<McpEventRingEntry, bool> matches) =>
        [.. entries.Where(entry => entry.Position > position && matches(entry))];
}
