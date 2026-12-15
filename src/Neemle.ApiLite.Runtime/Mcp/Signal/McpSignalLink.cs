namespace Neemle.ApiLite;

internal sealed class McpSignalLink(
    IMcpChangeSignal signal, Action<McpSignalKind> handler, McpSignalStatus status, TimeProvider time) : IDisposable
{
    private const int FreeRefusals = 2;

    private const int MostRefusals = 128;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(5);

    private readonly object gate = new();

    private IDisposable? signalled;

    private bool asking;

    private bool accepted;

    private bool disposed;

    private int refusals;

    private long refusedAt;

    internal bool Subscribe()
    {
        if (Start() is { } started) Task.WhenAny(started, Task.Delay(Patience, time)).Wait();
        lock (gate) return accepted;
    }

    public void Dispose()
    {
        IDisposable? held;
        lock (gate)
        {
            disposed = true;
            held = signalled;
        }

        held?.Dispose();
    }

    private Task? Start()
    {
        lock (gate)
        {
            if (accepted || asking || disposed || !Due()) return null;
            asking = true;
        }

        return Task.Factory.StartNew(
            Ask, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private bool Due() =>
        refusals < FreeRefusals || (refusals < MostRefusals && time.GetElapsedTime(refusedAt) >= Pause());

    private TimeSpan Pause() => TimeSpan.FromSeconds(
        Math.Min(LongestPause.TotalSeconds, Math.Pow(2, refusals - FreeRefusals)));

    private void Ask()
    {
        try
        {
            Accept(signal.Subscribe(handler));
        }
        catch (Exception)
        {
            Refuse();
        }
    }

    private void Accept(IDisposable subscription)
    {
        bool late;
        lock (gate)
        {
            asking = false;
            accepted = true;
            signalled = subscription;
            late = disposed;
        }

        if (late) subscription.Dispose();
    }

    private void Refuse()
    {
        status.Refused();
        lock (gate)
        {
            asking = false;
            refusals++;
            refusedAt = time.GetTimestamp();
        }
    }
}
