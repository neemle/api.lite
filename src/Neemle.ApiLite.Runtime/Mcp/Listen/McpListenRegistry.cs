namespace Neemle.ApiLite;

internal sealed class McpListenRegistry(CancellationToken stopping = default)
{
    private readonly object gate = new();

    private readonly HashSet<McpListenSubscription> open = [];

    private TaskCompletionSource<McpListenSubscription> added = Announcement();

    private int dropped;

    internal CancellationToken Stopping => stopping;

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

    internal void Add(McpListenSubscription subscription)
    {
        TaskCompletionSource<McpListenSubscription> announced;
        lock (gate)
        {
            open.Add(subscription);
            announced = added;
            added = Announcement();
        }

        announced.SetResult(subscription);
    }

    internal void Remove(McpListenSubscription subscription)
    {
        lock (gate) open.Remove(subscription);
        if (subscription.Dropped.IsCancellationRequested) Interlocked.Increment(ref dropped);
        subscription.MarkRemoved();
    }

    private static TaskCompletionSource<McpListenSubscription> Announcement() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
