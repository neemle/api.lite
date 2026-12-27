namespace Neemle.ApiLite.Tests;

internal sealed class FailingTypeRegistry : IMcpEventTypeRegistry
{
    private readonly InMemoryMcpEventTypeRegistry inner =
        new(() => McpEventDelivery.Poll | McpEventDelivery.Push, new EventsSignalRecorder());

    internal bool Failing { get; set; }

    public long Version => inner.Version;

    public McpEventTypeSnapshot Snapshot() =>
        Failing ? throw new InvalidOperationException("the registry failed") : inner.Snapshot();

    public long Add(McpEventType type) => inner.Add(type);

    public long Remove(string name) => inner.Remove(name);

    public long Apply(IReadOnlyList<McpEventTypeChange> batch) => inner.Apply(batch);
}
