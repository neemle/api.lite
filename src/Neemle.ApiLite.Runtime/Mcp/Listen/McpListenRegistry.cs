namespace Neemle.ApiLite;

internal sealed class McpListenRegistry : IDisposable
{
    private readonly McpOpenSet<McpListenSubscription> open = new();

    private readonly CancellationToken stopping;

    private McpSignalLink? link;

    private long toolsChanges;

    private long eventsChanges;

    private int dropped;

    internal McpListenRegistry(CancellationToken stopping = default) => this.stopping = stopping;

    internal CancellationToken Stopping => stopping;

    internal (long Tools, long Events) Changes => open.Read(_ => (toolsChanges, eventsChanges));

    internal int DroppedCount => Volatile.Read(ref dropped);

    internal IReadOnlyList<McpListenSubscription> Open => open.Read<McpListenSubscription[]>(all => [.. all]);

    internal Task<McpListenSubscription> NextAdded => open.NextAdded;

    internal void Attach(IMcpChangeSignal signal, McpSignalStatus status, TimeProvider time) =>
        link = new McpSignalLink(signal, OnSignal, status, time);

    internal Task<Task<bool>> AskAsync() => link?.AskAsync() ?? Task.FromResult(Task.FromResult(true));

    internal Task Removal(McpListenSubscription subscription) => subscription.Removed;

    internal void Add(McpListenSubscription subscription, (long Tools, long Events) seen) =>
        open.Add(subscription, () => Missed(subscription, seen));

    internal void Remove(McpListenSubscription subscription)
    {
        open.Remove(subscription);
        if (subscription.Dropped.IsCancellationRequested) Interlocked.Increment(ref dropped);
        subscription.MarkRemoved();
    }

    public void Dispose() => link?.Dispose();

    // The kinds that changed while the acknowledgement was written. The counters are compared under the lock of the
    // open set; the answer runs outside it.
    private Action Missed(McpListenSubscription subscription, (long Tools, long Events) seen)
    {
        var (tools, events) = (toolsChanges != seen.Tools, eventsChanges != seen.Events);
        return () =>
        {
            if (tools) subscription.NotifyToolsChanged();
            if (events) subscription.NotifyEventsChanged();
        };
    }

    private void OnSignal(McpSignalKind kind)
    {
        // MUTANT AC1: EventsChanged is ignored.
        if (kind != McpSignalKind.ToolsChanged) return;
        var events = kind == McpSignalKind.EventsChanged;
        var current = open.Read<McpListenSubscription[]>(all =>
        {
            if (events) eventsChanges++;
            else toolsChanges++;
            return [.. all];
        });

        foreach (var subscription in current)
            if (events) subscription.NotifyEventsChanged();
            else subscription.NotifyToolsChanged();
    }
}
