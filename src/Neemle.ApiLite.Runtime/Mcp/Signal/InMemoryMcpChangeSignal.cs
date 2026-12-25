namespace Neemle.ApiLite;

// The default signal: in process, thread safe, no package. Each subscriber has a pump of its own: a small queue of
// pending kinds and at most one task that drains it, one call after the other, in the order published. Publish only
// hands a kind to each queue and returns, so it never runs a subscriber and never waits for one. A subscriber that
// throws is counted (FailedCount) and the next kind is still delivered; a subscriber that never returns holds one pool
// thread of its own and nothing else, and its queue is bounded: past the limit a signal is dropped and counted
// (DroppedCount) only when its kind is already waiting or is not a defined kind, so a kind is never lost to a burst
// of another and the queue holds at most the limit plus one entry per defined kind. The queue is a plain Queue under
// a lock the subscriber owns, held only to move an item in or out, never while a handler runs.
public sealed class InMemoryMcpChangeSignal : IMcpChangeSignal
{
    // How many kinds one subscriber may have waiting behind the call it is in. Past it a kind already waiting, or one
    // that is not defined, is dropped and counted.
    public const int DefaultPendingLimit = 64;

    private readonly object gate = new();
    private readonly int pendingLimit;
    private readonly Subscription? outbound;
    private readonly Lazy<Guid> origin;
    private Subscription[] subscribers = [];
    private long dropped;
    private long failed;

    public InMemoryMcpChangeSignal(int pendingLimit = DefaultPendingLimit)
        : this(null, McpInstanceIdSource.Shared, pendingLimit)
    {
    }

    internal InMemoryMcpChangeSignal(
        Action<McpSignalKind, Guid>? remote, McpRandomSource random, int pendingLimit = DefaultPendingLimit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pendingLimit, 1);
        this.pendingLimit = pendingLimit;
        origin = new Lazy<Guid>(() => NewInstanceId(random));
        if (remote is not null) outbound = new Subscription(this, kind => remote(kind, InstanceId));
    }

    internal Guid InstanceId => origin.Value;

    internal bool Distributes => outbound is not null;

    public int SubscriberCount => Volatile.Read(ref subscribers).Length;

    // Kinds dropped because a subscriber's queue was full, summed over every subscriber.
    public long DroppedCount => Interlocked.Read(ref dropped);

    // Handler calls that threw, summed over every subscriber.
    public long FailedCount => Interlocked.Read(ref failed);

    public void Publish(McpSignalKind kind)
    {
        Deliver(kind);
        if (outbound is null) return;
        using var ambient = ExecutionContext.SuppressFlow();
        outbound.Enqueue(kind);
    }

    internal void Deliver(McpSignalKind kind)
    {
        foreach (var subscription in Volatile.Read(ref subscribers)) subscription.Enqueue(kind);
    }

    public IDisposable Subscribe(Action<McpSignalKind> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var subscription = new Subscription(this, handler);
        lock (gate) subscribers = [.. subscribers, subscription];
        return subscription;
    }

    private static Guid NewInstanceId(McpRandomSource random)
    {
        Span<byte> bytes = stackalloc byte[16];
        random.Fill(bytes);
        return new Guid(bytes);
    }

    private void Remove(Subscription subscription)
    {
        lock (gate) subscribers = [.. subscribers.Where(x => !ReferenceEquals(x, subscription))];
    }

    private sealed class Subscription(InMemoryMcpChangeSignal owner, Action<McpSignalKind> handler) : IDisposable
    {
        private readonly object queueGate = new();
        private readonly Queue<McpSignalKind> pending = new();
        private bool running;
        private bool disposed;

        private bool Crowded(McpSignalKind kind) => !Enum.IsDefined(kind) || pending.Contains(kind);

        internal void Enqueue(McpSignalKind kind)
        {
            lock (queueGate)
            {
                if (pending.Count >= owner.pendingLimit && Crowded(kind))
                {
                    Interlocked.Increment(ref owner.dropped);
                    return;
                }
                pending.Enqueue(kind);
                if (running) return;
                running = true;
            }
            _ = Task.Run(Pump);
        }

        // One pump runs at a time per subscription (running), so the handler is never called twice at once. A
        // subscription disposed meanwhile ends the pump at the next item and drops what was queued.
        private void Pump()
        {
            while (true)
            {
                McpSignalKind kind;
                lock (queueGate)
                {
                    if (disposed || pending.Count == 0)
                    {
                        pending.Clear();
                        running = false;
                        return;
                    }
                    kind = pending.Dequeue();
                }
                try
                {
                    handler(kind);
                }
                catch (Exception)
                {
                    Interlocked.Increment(ref owner.failed);
                }
            }
        }

        public void Dispose()
        {
            lock (queueGate)
            {
                if (disposed) return;
                disposed = true;
                pending.Clear();
            }
            owner.Remove(this);
        }
    }
}
