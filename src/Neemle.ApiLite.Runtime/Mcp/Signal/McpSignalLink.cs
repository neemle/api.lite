namespace Neemle.ApiLite;

internal sealed class McpSignalLink : IDisposable
{
    private const int FreeRefusals = 2;

    private const int MostRefusals = 128;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(5);

    private readonly object gate = new();

    private readonly IMcpChangeSignal signal;

    private readonly Action<McpSignalKind> handler;

    private readonly McpSignalStatus status;

    private readonly TimeProvider time;

    private IDisposable? signalled;

    private Task<bool>? attempt;

    private bool accepted;

    private bool disposed;

    private int refusals;

    private long askedAt;

    private long refusedAt;

    internal McpSignalLink(
        IMcpChangeSignal signal, Action<McpSignalKind> handler, McpSignalStatus status, TimeProvider time)
    {
        this.signal = signal;
        this.handler = handler;
        this.status = status;
        this.time = time;
        if (signal is not InMemoryMcpChangeSignal) return;
        signalled = signal.Subscribe(handler);
        accepted = true;
    }

    internal async Task<Task<bool>> AskAsync()
    {
        var (outcome, left) = Current();
        if (!outcome.IsCompleted && left > TimeSpan.Zero)
            await Task.WhenAny(outcome, Task.Delay(left, time)).ConfigureAwait(false);
        return outcome;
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

    private (Task<bool> Outcome, TimeSpan Left) Current()
    {
        lock (gate)
        {
            if (!accepted && attempt is null && !disposed && Due())
            {
                askedAt = time.GetTimestamp();
                attempt = Task.Factory.StartNew(
                    Ask, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            }

            return attempt is null
                ? (Task.FromResult(accepted), TimeSpan.Zero)
                : (attempt, Patience - time.GetElapsedTime(askedAt));
        }
    }

    private bool Due() =>
        refusals < FreeRefusals || (refusals < MostRefusals && time.GetElapsedTime(refusedAt) >= Pause());

    private TimeSpan Pause() => TimeSpan.FromSeconds(
        Math.Min(LongestPause.TotalSeconds, Math.Pow(2, refusals - FreeRefusals)));

    private bool Ask()
    {
        try
        {
            Accept(signal.Subscribe(handler));
            return true;
        }
        catch (Exception)
        {
            Refuse();
            return false;
        }
    }

    private void Accept(IDisposable subscription)
    {
        bool late;
        lock (gate)
        {
            attempt = null;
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
            attempt = null;
            refusals++;
            refusedAt = time.GetTimestamp();
        }
    }
}
