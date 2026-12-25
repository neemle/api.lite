namespace Neemle.ApiLite.Tests;

internal sealed class PushHttpClock : TimeProvider
{
    internal static readonly TimeSpan ReadEvery = TimeSpan.FromMilliseconds(4321);

    private readonly ManualTimeProvider inner = new();

    private readonly SemaphoreSlim armed = new(0);

    public override long TimestampFrequency => inner.TimestampFrequency;

    public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

    public override long GetTimestamp() => inner.GetTimestamp();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = inner.CreateTimer(callback, state, dueTime, period);
        if (dueTime == ReadEvery) armed.Release();
        return timer;
    }

    internal async Task TickAsync(CancellationToken token)
    {
        await armed.WaitAsync(token);
        inner.Advance(ReadEvery);
    }
}
