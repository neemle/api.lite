namespace Neemle.ApiLite.Tests;

internal sealed class RefusingSignal : IMcpChangeSignal
{
    private readonly SyncChangeSignal accepting = new();

    internal bool Refusing { get; set; } = true;

    internal int Asked { get; private set; }

    public void Publish(McpSignalKind kind) => accepting.Publish(kind);

    public IDisposable Subscribe(Action<McpSignalKind> handler)
    {
        Asked++;
        return Refusing ? throw new InvalidOperationException("bus not connected") : accepting.Subscribe(handler);
    }
}
