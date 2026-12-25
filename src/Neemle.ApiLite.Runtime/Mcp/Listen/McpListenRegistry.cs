namespace Neemle.ApiLite;

internal sealed class McpListenRegistry : IDisposable
{
    private readonly McpOpenSet<McpListenSubscription> open = new();

    private readonly CancellationToken stopping;

    private McpSignalLink? link;

    private long changes;

    private int dropped;

    internal McpListenRegistry(CancellationToken stopping = default) => this.stopping = stopping;

    internal CancellationToken Stopping => stopping;

    internal long Changes => open.Read(_ => changes);

    internal int DroppedCount => Volatile.Read(ref dropped);

    internal IReadOnlyList<McpListenSubscription> Open => open.Read<McpListenSubscription[]>(all => [.. all]);

    internal Task<McpListenSubscription> NextAdded => open.NextAdded;

    internal void Attach(IMcpChangeSignal signal, McpSignalStatus status, TimeProvider time) =>
        link = new McpSignalLink(signal, OnSignal, status, time);

    internal Task<Task<bool>> AskAsync() => link?.AskAsync() ?? Task.FromResult(Task.FromResult(true));

    internal Task Removal(McpListenSubscription subscription) => subscription.Removed;

    internal void Add(McpListenSubscription subscription, long changesSeen) =>
        open.Add(subscription, () => changes != changesSeen ? subscription.NotifyToolsChanged : null);

    internal void Remove(McpListenSubscription subscription)
    {
        open.Remove(subscription);
        if (subscription.Dropped.IsCancellationRequested) Interlocked.Increment(ref dropped);
        subscription.MarkRemoved();
    }

    public void Dispose() => link?.Dispose();

    private void OnSignal(McpSignalKind kind)
    {
        if (kind != McpSignalKind.ToolsChanged) return;
        var current = open.Read<McpListenSubscription[]>(all =>
        {
            changes++;
            return [.. all];
        });

        foreach (var subscription in current) subscription.NotifyToolsChanged();
    }
}
