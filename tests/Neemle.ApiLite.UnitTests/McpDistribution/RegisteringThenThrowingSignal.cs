using System.Collections.Concurrent;

namespace Neemle.ApiLite.Tests;

internal sealed class RegisteringThenThrowingSignal : IMcpChangeSignal
{
    internal ConcurrentQueue<Action<McpSignalKind>> Handlers { get; } = new();

    internal bool Refusing { get; set; } = true;

    public void Publish(McpSignalKind kind)
    {
        foreach (var handler in Handlers) handler(kind);
    }

    public IDisposable Subscribe(Action<McpSignalKind> handler)
    {
        Handlers.Enqueue(handler);
        return Refusing ? throw new TimeoutException("bus did not confirm") : new CancellationTokenSource();
    }
}
