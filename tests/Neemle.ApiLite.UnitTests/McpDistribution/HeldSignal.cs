namespace Neemle.ApiLite.Tests;

internal sealed class HeldSignal : IMcpChangeSignal
{
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    private readonly SyncChangeSignal accepting = new();

    private int asked;

    internal ManualResetEventSlim Entered { get; } = new();

    internal ManualResetEventSlim Release { get; } = new();

    internal ManualResetEventSlim Ended { get; } = new();

    internal int Asked => Volatile.Read(ref asked);

    internal bool Fails { get; set; }

    public void Publish(McpSignalKind kind) => accepting.Publish(kind);

    public IDisposable Subscribe(Action<McpSignalKind> handler)
    {
        Interlocked.Increment(ref asked);
        Entered.Set();
        if (!Release.Wait(Longest) || Fails) throw new TimeoutException("not confirmed");
        return new Ending(accepting.Subscribe(handler), Ended);
    }

    private sealed class Ending(IDisposable inner, ManualResetEventSlim ended) : IDisposable
    {
        public void Dispose()
        {
            inner.Dispose();
            ended.Set();
        }
    }
}
