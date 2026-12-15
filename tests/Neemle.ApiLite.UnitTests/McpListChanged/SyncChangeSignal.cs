namespace Neemle.ApiLite.Tests;

internal sealed class SyncChangeSignal : IMcpChangeSignal
{
    private readonly List<Action<McpSignalKind>> handlers = [];

    internal int Subscribers
    {
        get
        {
            lock (handlers) return handlers.Count;
        }
    }

    public void Publish(McpSignalKind kind)
    {
        Action<McpSignalKind>[] current;
        lock (handlers) current = [.. handlers];
        foreach (var handler in current) handler(kind);
    }

    public IDisposable Subscribe(Action<McpSignalKind> handler)
    {
        lock (handlers) handlers.Add(handler);
        return new Ending(() =>
        {
            lock (handlers) handlers.Remove(handler);
        });
    }

    private sealed class Ending(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}
