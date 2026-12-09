namespace Neemle.ApiLite;

internal sealed class McpIndexCache
{
    private Entry? latest;
    private int builds;

    internal int Builds => Volatile.Read(ref builds);

    internal McpToolIndex For(long version, IReadOnlyList<McpToolSpec> tools)
    {
        var held = Volatile.Read(ref latest);
        if (held is not null && held.Version == version && held.Index.Tools.SequenceEqual(tools)) return held.Index;
        var index = new McpToolIndex(tools);
        Interlocked.Increment(ref builds);
        Volatile.Write(ref latest, new Entry(version, index));
        return index;
    }

    private sealed record Entry(long Version, McpToolIndex Index);
}
