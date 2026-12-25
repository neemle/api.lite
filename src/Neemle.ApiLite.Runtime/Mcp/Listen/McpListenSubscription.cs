namespace Neemle.ApiLite;

internal sealed class McpListenSubscription(
    string id, McpCaller caller, bool toolsListChanged, int queueFrames, bool eventsListChanged = false)
{
    private readonly Queue<ReadOnlyMemory<byte>> pending = new();

    private readonly ReadOnlyMemory<byte> changed = McpListenFrames.ToolsListChanged(id);

    private readonly ReadOnlyMemory<byte> eventsChanged = McpListenFrames.EventsListChanged(id);

    private readonly SemaphoreSlim ready = new(0);

    private readonly CancellationTokenSource dropping = new();

    private readonly TaskCompletionSource removed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal string Id => id;

    internal McpCaller Caller => caller;

    internal bool ToolsListChanged { get; private set; } = toolsListChanged;

    internal bool EventsListChanged { get; private set; } = eventsListChanged;

    internal CancellationToken Dropped => dropping.Token;

    internal Task Removed => removed.Task;

    internal bool Send(ReadOnlyMemory<byte> json)
    {
        lock (pending)
        {
            if (Ended) return false;
            if (pending.Count < queueFrames)
            {
                Enqueue(json);
                return true;
            }

            _ = dropping.CancelAsync();
            return false;
        }
    }

    // MUTANT AC2: a stream is told of a kind it did not ask for.
    internal void NotifyToolsChanged() => Wait(changed);

    internal void NotifyEventsChanged() => Wait(eventsChanged);

    private bool Ended => removed.Task.IsCompleted || dropping.IsCancellationRequested;

    // At most one notification of each kind waits, so they bypass the queue admission limit: two kinds behind one
    // slow write do not drop the stream. They are still counted in the queue.
    private void Wait(ReadOnlyMemory<byte> notification)
    {
        lock (pending)
        {
            // MUTANT AC8: a waiting notification is counted against the queue bound.
            if (Ended || pending.Contains(notification)) return;
            if (pending.Count < queueFrames) Enqueue(notification);
            else _ = dropping.CancelAsync();
        }
    }

    private void Enqueue(ReadOnlyMemory<byte> frame)
    {
        pending.Enqueue(frame);
        ready.Release();
    }

    internal async Task<ReadOnlyMemory<byte>> NextAsync(CancellationToken token)
    {
        await ready.WaitAsync(token);
        lock (pending) return pending.Dequeue();
    }

    internal void Decline() => (ToolsListChanged, EventsListChanged) = (false, false);

    internal void MarkRemoved() => removed.TrySetResult();
}
