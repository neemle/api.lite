namespace Neemle.ApiLite;

internal sealed class McpEventRing(long start)
{
    private readonly Queue<McpEventRingEntry> entries = new();

    internal long Head { get; private set; } = start;

    internal McpEventRingEntry Add(McpEventRingEntry draft, int capacity)
    {
        var entry = draft with { Position = ++Head };
        entries.Enqueue(entry);
        if (entries.Count > capacity) entries.Dequeue();
        return entry;
    }

    internal bool Lost(long after) => after < Head - entries.Count;

    internal List<McpEventRingEntry> After(long position, Func<McpEventRingEntry, bool> matches) =>
        [.. entries.Where(entry => entry.Position > position && matches(entry))];
}
