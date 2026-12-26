using Xunit;
using static Neemle.ApiLite.Tests.EventSourceRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventSourceOrderTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    [Fact(DisplayName = "[UC-045] [APIL-165] a clock stepped back gives an occurrence the time of the one before it "
        + "of its event type, and the clock's again once it has passed that; another type keeps its own")]
    public async Task A_clock_stepped_back_does_not_turn_the_timestamps_back()
    {
        var clock = new SetClock { Now = Start.AddSeconds(10) };
        var source = Source(o => o.TimeProvider = clock);
        var first = await From(source);

        var one = await Publish(source);
        clock.Now = Start;
        var two = await Publish(source);
        var other = await Publish(source, "parcels");
        clock.Now = Start.AddSeconds(11);
        var three = await Publish(source);
        var read = await Read(source, first);

        DateTimeOffset[] expected = [Start.AddSeconds(10), Start.AddSeconds(10), Start.AddSeconds(11)];
        DateTimeOffset[] published = [one.Timestamp, two.Timestamp, three.Timestamp];
        Assert.Equal(expected, published);
        Assert.Equal(expected, read.Events.Select(e => e.Timestamp));
        Assert.Equal(Start, other.Timestamp);
    }

    [Fact(DisplayName = "[UC-045] [APIL-165] a publication that overtakes one already holding an earlier time does "
        + "not put a later timestamp before that earlier one in cursor order")]
    public async Task Concurrent_publications_keep_their_timestamps_in_cursor_order()
    {
        using var held = new Held();
        var clock = new HeldClock();
        var source = Source(o => o.TimeProvider = clock);
        var first = await From(source);
        clock.HoldNext(held);

        var early = OnItsOwnThread(source);
        Assert.True(held.AtSeam.Wait(Bound));
        Thread? second = null;
        var late = OnItsOwnThread(source, thread => Volatile.Write(ref second, thread));
        // The held one is let go once the second has either overtaken it, or is blocked behind it, as it is in a
        // source that takes the time under its lock. The bound only detects a failure.
        Assert.True(SpinWait.SpinUntil(() => late.IsCompleted || Blocked(Volatile.Read(ref second)), Bound));
        held.Release.Set();
        await Task.WhenAll(early, late);
        var read = await Read(source, first);

        var times = read.Events.Select(e => e.Timestamp).ToArray();
        Assert.Equal(2, times.Length);
        Assert.Equal(times.Order(), times);
    }

    private static Task<McpEventOccurrence> OnItsOwnThread(IMcpEventSource source, Action<Thread>? started = null) =>
        Task.Factory.StartNew(
            () =>
            {
                started?.Invoke(Thread.CurrentThread);
                return Publish(source);
            },
            TaskCreationOptions.LongRunning).Unwrap();

    private static bool Blocked(Thread? thread) =>
        thread is not null && (thread.ThreadState & System.Threading.ThreadState.WaitSleepJoin) != 0;

    private sealed class SetClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    // A second later at every reading. The first reading after HoldNext has taken its time and then waits.
    private sealed class HeldClock : TimeProvider
    {
        private int readings;
        private Held? hold;

        internal void HoldNext(Held held) => Volatile.Write(ref hold, held);

        public override DateTimeOffset GetUtcNow()
        {
            var now = Start.AddSeconds(Interlocked.Increment(ref readings));
            if (Interlocked.Exchange(ref hold, null) is { } held)
            {
                held.AtSeam.Set();
                held.Release.Wait(Bound);
            }

            return now;
        }
    }
}
