using System.Threading.Channels;

namespace Neemle.ApiLite.Tests;

internal sealed class PushClock : TimeProvider
{
    internal static readonly TimeSpan WriteLimit = TimeSpan.FromMilliseconds(7777);

    private readonly ManualTimeProvider inner = new();

    private readonly Channel<TimeSpan> armed = Channel.CreateUnbounded<TimeSpan>();

    public override long TimestampFrequency => inner.TimestampFrequency;

    public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

    public override long GetTimestamp() => inner.GetTimestamp();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = inner.CreateTimer(callback, state, dueTime, period);
        if (dueTime != Timeout.InfiniteTimeSpan && dueTime != WriteLimit) armed.Writer.TryWrite(dueTime);
        return timer;
    }

    internal void Advance(int milliseconds) => inner.Advance(TimeSpan.FromMilliseconds(milliseconds));

    internal async Task<int> ArmedAsync()
    {
        using var detector = new CancellationTokenSource(McpListenRig.Detector);
        return (int)(await armed.Reader.ReadAsync(detector.Token)).TotalMilliseconds;
    }
}
