namespace Neemle.ApiLite;

public sealed class InMemoryMcpEventTypeRegistry : IMcpEventTypeRegistry
{
    private readonly Func<McpEventDelivery> enabled;
    private readonly IMcpChangeSignal? signal;
    private McpEventTypeSnapshot state = McpEventTypeSnapshot.Empty;

    public InMemoryMcpEventTypeRegistry(Func<McpEventDelivery> enabled, IMcpChangeSignal? signal = null)
    {
        ArgumentNullException.ThrowIfNull(enabled);
        this.enabled = enabled;
        this.signal = signal;
    }

    public long Version => Volatile.Read(ref state).Version;

    internal Action? BeforePublish { get; set; }

    public McpEventTypeSnapshot Snapshot() => Volatile.Read(ref state);

    public long Add(McpEventType type) => Apply([McpEventTypeChange.Add(type)]);

    public long Remove(string name) => Apply([McpEventTypeChange.Remove(name)]);

    public long Apply(IReadOnlyList<McpEventTypeChange> batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var changes = batch.ToArray();
        while (true)
        {
            var current = Volatile.Read(ref state);
            var next = McpEventTypeDraft.Next(current, changes, enabled());
            if (ReferenceEquals(next, current)) return current.Version;
            BeforePublish?.Invoke();
            if (!ReferenceEquals(Interlocked.CompareExchange(ref state, next, current), current)) continue;
            signal?.Publish(McpSignalKind.EventsChanged);
            return next.Version;
        }
    }
}
