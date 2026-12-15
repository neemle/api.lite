namespace Neemle.ApiLite.Tests;

internal sealed class BlockedSignal : IMcpChangeSignal
{
    internal ManualResetEventSlim Entered { get; } = new();

    internal ManualResetEventSlim Release { get; } = new();

    public void Publish(McpSignalKind kind)
    {
    }

    public IDisposable Subscribe(Action<McpSignalKind> handler)
    {
        Entered.Set();
        Release.Wait(TimeSpan.FromSeconds(30));
        return new CancellationTokenSource();
    }
}
