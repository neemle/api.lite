namespace Neemle.ApiLite.Tests;

internal sealed class SplitTimeProvider : TimeProvider
{
    private readonly List<(TimerCallback Callback, object? State)> timers = [];
    private long elapsed;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => elapsed;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        timers.Add((callback, state));
        return new IdleTimer();
    }

    internal void PassTimestamp(TimeSpan span) => elapsed += span.Ticks;

    internal void FireTimers() => timers.ForEach(timer => timer.Callback(timer.State));

    private sealed class IdleTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
