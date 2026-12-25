namespace Neemle.ApiLite;

internal sealed class McpListenRegistry : IDisposable
{
    private readonly object gate = new();

    private readonly HashSet<McpListenSubscription> open = [];

    private readonly CancellationToken stopping;

    private McpSignalLink? link;

    private readonly McpAnnouncement<McpListenSubscription> added = new();

    private long changes;

    private int dropped;

    internal McpListenRegistry(CancellationToken stopping = default) => this.stopping = stopping;

    internal CancellationToken Stopping => stopping;

    internal long Changes
    {
        get
        {
            lock (gate) return changes;
        }
    }

    internal int DroppedCount => Volatile.Read(ref dropped);

    internal IReadOnlyList<McpListenSubscription> Open
    {
        get
        {
            lock (gate) return [.. open];
        }
    }

    internal Task<McpListenSubscription> NextAdded
    {
        get
        {
            lock (gate) return added.Next;
        }
    }

    internal void Attach(IMcpChangeSignal signal, McpSignalStatus status, TimeProvider time) =>
        link = new McpSignalLink(signal, OnSignal, status, time);

    internal Task<Task<bool>> AskAsync() => link?.AskAsync() ?? Task.FromResult(Task.FromResult(true));

    internal Task Removal(McpListenSubscription subscription) => subscription.Removed;

    internal void Add(McpListenSubscription subscription, long changesSeen)
    {
        TaskCompletionSource<McpListenSubscription> announced;
        bool missed;
        lock (gate)
        {
            open.Add(subscription);
            missed = changes != changesSeen;
            announced = added.Take();
        }

        if (missed) subscription.NotifyToolsChanged();
        announced.SetResult(subscription);
    }

    internal void Remove(McpListenSubscription subscription)
    {
        lock (gate) open.Remove(subscription);
        if (subscription.Dropped.IsCancellationRequested) Interlocked.Increment(ref dropped);
        subscription.MarkRemoved();
    }

    public void Dispose() => link?.Dispose();

    private void OnSignal(McpSignalKind kind)
    {
        if (kind != McpSignalKind.ToolsChanged) return;
        McpListenSubscription[] current;
        lock (gate)
        {
            changes++;
            current = [.. open];
        }

        foreach (var subscription in current) subscription.NotifyToolsChanged();
    }
}
