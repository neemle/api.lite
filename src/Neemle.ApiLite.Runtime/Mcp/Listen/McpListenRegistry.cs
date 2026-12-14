namespace Neemle.ApiLite;

internal sealed class McpListenRegistry : IDisposable
{
    private readonly object gate = new();

    private readonly HashSet<McpListenSubscription> open = [];

    private readonly CancellationToken stopping;

    private readonly IDisposable? signalled;

    private TaskCompletionSource<McpListenSubscription> added = Announcement();

    private long changes;

    private int dropped;

    internal McpListenRegistry(CancellationToken stopping = default, IMcpChangeSignal? signal = null)
    {
        this.stopping = stopping;
        signalled = signal?.Subscribe(OnSignal);
    }

    internal CancellationToken Stopping => stopping;

    internal long Changes => Interlocked.Read(ref changes);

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
            lock (gate) return added.Task;
        }
    }

    internal Task Removal(McpListenSubscription subscription) => subscription.Removed;

    internal void Add(McpListenSubscription subscription, long changesSeen)
    {
        TaskCompletionSource<McpListenSubscription> announced;
        lock (gate)
        {
            open.Add(subscription);
            announced = added;
            added = Announcement();
        }

        if (Changes != changesSeen) subscription.NotifyToolsChanged();
        announced.SetResult(subscription);
    }

    internal void Remove(McpListenSubscription subscription)
    {
        lock (gate) open.Remove(subscription);
        if (subscription.Dropped.IsCancellationRequested) Interlocked.Increment(ref dropped);
        subscription.MarkRemoved();
    }

    public void Dispose() => signalled?.Dispose();

    private void OnSignal(McpSignalKind kind)
    {
        if (kind != McpSignalKind.ToolsChanged) return;
        Interlocked.Increment(ref changes);
        foreach (var subscription in Open) subscription.NotifyToolsChanged();
    }

    private static TaskCompletionSource<McpListenSubscription> Announcement() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
