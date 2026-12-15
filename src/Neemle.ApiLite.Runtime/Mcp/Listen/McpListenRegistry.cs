using Microsoft.Extensions.Logging;

namespace Neemle.ApiLite;

internal sealed class McpListenRegistry : IDisposable
{
    private readonly object gate = new();

    private readonly object subscribing = new();

    private readonly HashSet<McpListenSubscription> open = [];

    private readonly CancellationToken stopping;

    private readonly ILogger? log;

    private IMcpChangeSignal? toSubscribe;

    private IDisposable? signalled;

    private TaskCompletionSource<McpListenSubscription> added = Announcement();

    private long changes;

    private int dropped;

    internal McpListenRegistry(
        CancellationToken stopping = default, IMcpChangeSignal? signal = null, ILogger? log = null)
    {
        this.stopping = stopping;
        this.log = log;
        toSubscribe = signal;
        Subscribe();
    }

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
            lock (gate) return added.Task;
        }
    }

    internal bool Subscribe()
    {
        lock (subscribing)
        {
            if (toSubscribe is null) return true;
            try
            {
                signalled = toSubscribe.Subscribe(OnSignal);
                toSubscribe = null;
            }
            catch (Exception refusal)
            {
                log?.LogWarning(refusal, "Neemle.ApiLite: the MCP change signal refused the subscription; "
                    + "tools.listChanged is not offered until it accepts");
            }

            return toSubscribe is null;
        }
    }

    internal Task Removal(McpListenSubscription subscription) => subscription.Removed;

    internal void Add(McpListenSubscription subscription, long changesSeen)
    {
        TaskCompletionSource<McpListenSubscription> announced;
        bool missed;
        lock (gate)
        {
            open.Add(subscription);
            missed = changes != changesSeen;
            announced = added;
            added = Announcement();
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

    public void Dispose() => signalled?.Dispose();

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

    private static TaskCompletionSource<McpListenSubscription> Announcement() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
