namespace Neemle.ApiLite.Tests;

internal sealed class SharedBus
{
    private readonly List<Action<McpSignalKind, Guid>> subscribers = [];

    internal int Subscribers
    {
        get
        {
            lock (subscribers) return subscribers.Count;
        }
    }

    internal void Subscribe(Action<McpSignalKind, Guid> handler)
    {
        lock (subscribers) subscribers.Add(handler);
    }

    internal void Publish(McpSignalKind kind, Guid origin)
    {
        Action<McpSignalKind, Guid>[] current;
        lock (subscribers) current = [.. subscribers];
        foreach (var handler in current) handler(kind, origin);
    }
}
