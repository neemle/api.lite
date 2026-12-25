using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushBoundedWriteTests
{
    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC4] a write that cannot start leaves no deadline timer armed")]
    public async Task A_write_that_cannot_start()
    {
        var time = new CountingTime();

        await Assert.ThrowsAsync<InvalidOperationException>(() => McpBoundedWrite.RunAsync(
            () => throw new InvalidOperationException("no start"), TimeSpan.FromHours(1), time,
            () => Task.CompletedTask));

        Assert.Equal((1, 0), (time.Made, time.Live));
    }

    private sealed class CountingTime : TimeProvider
    {
        internal int Made { get; private set; }

        internal int Live { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Made++;
            Live++;
            return new CountedTimer(base.CreateTimer(callback, state, dueTime, period), () => Live--);
        }
    }

    private sealed class CountedTimer(ITimer timer, Action disposed) : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);

        public void Dispose()
        {
            disposed();
            timer.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            disposed();
            return timer.DisposeAsync();
        }
    }
}
