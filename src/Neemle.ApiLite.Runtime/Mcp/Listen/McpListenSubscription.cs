namespace Neemle.ApiLite;

internal sealed class McpListenSubscription(string id, McpCaller caller, bool toolsListChanged, int queueFrames)
{
    private readonly Queue<ReadOnlyMemory<byte>> pending = new();

    private readonly ReadOnlyMemory<byte> changed = McpListenFrames.ToolsListChanged(id);

    private readonly SemaphoreSlim ready = new(0);

    private readonly CancellationTokenSource dropping = new();

    private readonly TaskCompletionSource removed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal string Id => id;

    internal McpCaller Caller => caller;

    internal bool ToolsListChanged { get; private set; } = toolsListChanged;

    internal CancellationToken Dropped => dropping.Token;

    internal Task Removed => removed.Task;

    internal bool Send(ReadOnlyMemory<byte> json)
    {
        lock (pending)
        {
            if (removed.Task.IsCompleted || dropping.IsCancellationRequested) return false;
            if (pending.Count < queueFrames)
            {
                pending.Enqueue(json);
                ready.Release();
                return true;
            }

            _ = dropping.CancelAsync();
            return false;
        }
    }

    internal void NotifyToolsChanged()
    {
        if (!ToolsListChanged) return;
        lock (pending)
        {
            if (!pending.Contains(changed)) Send(changed);
        }
    }

    internal async Task<ReadOnlyMemory<byte>> NextAsync(CancellationToken token)
    {
        await ready.WaitAsync(token);
        lock (pending) return pending.Dequeue();
    }

    internal void Decline() => ToolsListChanged = false;

    internal void MarkRemoved() => removed.TrySetResult();
}
