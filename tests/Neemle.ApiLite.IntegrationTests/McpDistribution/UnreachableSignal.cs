namespace Neemle.ApiLite.Tests;

internal sealed class UnreachableSignal : IMcpChangeSignal
{
    public void Publish(McpSignalKind kind)
    {
    }

    public IDisposable Subscribe(Action<McpSignalKind> handler) =>
        throw new InvalidOperationException("bus not connected");
}
