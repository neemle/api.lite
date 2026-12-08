using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class ManualTimeProviderTests
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Never = Timeout.InfiniteTimeSpan;

    [Fact(DisplayName = "[APIL-172] Advance moves GetUtcNow and GetTimestamp by exactly the advanced spans")]
    public void Advance_moves_both_clocks()
    {
        var time = new ManualTimeProvider();
        var utc = time.GetUtcNow();
        var stamp = time.GetTimestamp();

        time.Advance(TimeSpan.FromMinutes(2));
        time.Advance(TimeSpan.FromSeconds(3));

        Assert.Equal(utc + TimeSpan.FromSeconds(123), time.GetUtcNow());
        Assert.Equal(TimeSpan.FromSeconds(123), time.GetElapsedTime(stamp));
        Assert.Equal(TimeSpan.TicksPerSecond * 123, time.GetTimestamp() - stamp);
    }

    [Fact(DisplayName = "[APIL-172] a start instant given to the constructor is the first GetUtcNow, in UTC")]
    public void The_start_instant_is_the_first_reading()
    {
        var start = new DateTimeOffset(2030, 5, 6, 7, 8, 9, TimeSpan.FromHours(3));

        var time = new ManualTimeProvider(start);

        Assert.Equal(start, time.GetUtcNow());
        Assert.Equal(TimeSpan.Zero, time.GetUtcNow().Offset);
    }

    [Fact(DisplayName = "[APIL-172] three timers due in one Advance fire in due-time order, not creation order")]
    public void Due_timers_fire_in_due_time_order()
    {
        var time = new ManualTimeProvider();
        var stamp = time.GetTimestamp();
        var log = new List<string>();
        using var late = Timer(time, log, "c", 3 * Second, Never);
        using var early = Timer(time, log, "a", Second, Never);
        using var middle = Timer(time, log, "b", 2 * Second, Never);

        time.Advance(5 * Second);

        Assert.Equal(new[] { "a@1", "b@2", "c@3" }, log);
        Assert.Equal(5 * Second, time.GetElapsedTime(stamp));
    }

    [Fact(DisplayName = "[APIL-172] two timers due at the same instant fire in creation order")]
    public void Timers_due_together_fire_in_creation_order()
    {
        var time = new ManualTimeProvider();
        var log = new List<string>();
        using var first = Timer(time, log, "x", Second, Never);
        using var second = Timer(time, log, "y", Second, Never);
        using var third = Timer(time, log, "z", Second, Never);

        time.Advance(Second);

        Assert.Equal(new[] { "x@1", "y@1", "z@1" }, log);
    }

    [Fact(DisplayName = "[APIL-172] a timer that is not yet due does not fire, and fires once when it becomes due")]
    public void A_timer_fires_only_when_due()
    {
        var time = new ManualTimeProvider();
        var log = new List<string>();
        using var timer = Timer(time, log, "t", 10 * Second, Never);

        time.Advance(9 * Second);
        Assert.Empty(log);
        time.Advance(Second);

        Assert.Equal(new[] { "t@10" }, log);
    }

    [Fact(DisplayName = "[APIL-172] a timer changed before it is due does not fire at its old due time")]
    public void A_changed_timer_does_not_fire_at_the_old_time()
    {
        var time = new ManualTimeProvider();
        var log = new List<string>();
        using var p = Timer(time, log, "p", Second, Never);
        using var q = Timer(time, log, "q", 2 * Second, Never);
        using var r = Timer(time, log, "r", 3 * Second, Never);

        Assert.True(q.Change(10 * Second, Never));
        time.Advance(5 * Second);
        Assert.Equal(new[] { "p@1", "r@3" }, log);
        time.Advance(5 * Second);

        Assert.Equal(new[] { "p@1", "r@3", "q@10" }, log);
    }

    [Fact(DisplayName = "[APIL-172] timers created and changed after an Advance are due relative to the clock then")]
    public void Due_times_are_relative_to_the_clock_at_creation_and_change()
    {
        var time = new ManualTimeProvider();
        var origin = time.GetUtcNow();
        var log = new List<string>();
        time.Advance(10 * Second);
        using var c = At(time, origin, log, "c", 3 * Second);
        using var a = At(time, origin, log, "a", Second);
        using var b = At(time, origin, log, "b", 5 * Second);

        Assert.True(b.Change(2 * Second, Never));
        time.Advance(5 * Second);

        Assert.Equal(new[] { "a@11", "b@12", "c@13" }, log);
        Assert.Equal(15 * Second, time.GetUtcNow() - origin);
    }

    [Fact(DisplayName = "[APIL-172] a timer changed to an infinite due time never fires")]
    public void A_timer_changed_to_infinite_never_fires()
    {
        var time = new ManualTimeProvider();
        var log = new List<string>();
        using var timer = Timer(time, log, "t", Second, Never);

        Assert.True(timer.Change(Never, Never));
        time.Advance(TimeSpan.FromDays(1));

        Assert.Empty(log);
    }

    [Fact(DisplayName = "[APIL-172] a timer created with an infinite due time never fires")]
    public void A_timer_created_infinite_never_fires()
    {
        var time = new ManualTimeProvider();
        var log = new List<string>();
        using var timer = Timer(time, log, "t", Never, Second);

        time.Advance(TimeSpan.FromDays(1));

        Assert.Empty(log);
    }

    [Fact(DisplayName = "[APIL-172] a timer disposed before it is due does not fire; the others still do")]
    public void A_disposed_timer_does_not_fire()
    {
        var time = new ManualTimeProvider();
        var log = new List<string>();
        using var a = Timer(time, log, "a", Second, Never);
        using var b = Timer(time, log, "b", 2 * Second, Never);
        using var c = Timer(time, log, "c", 3 * Second, Never);

        b.Dispose();
        time.Advance(5 * Second);

        Assert.Equal(new[] { "a@1", "c@3" }, log);
    }

    [Fact(DisplayName = "[APIL-172] a timer disposed by an earlier callback of the same Advance does not fire")]
    public void A_timer_disposed_inside_the_advance_does_not_fire()
    {
        var time = new ManualTimeProvider();
        var log = new List<string>();
        ITimer? victim = null;
        using var killer = time.CreateTimer(_ => victim!.Dispose(), null, Second, Never);
        victim = Timer(time, log, "victim", 2 * Second, Never);
        using var after = Timer(time, log, "after", 3 * Second, Never);

        time.Advance(5 * Second);

        Assert.Equal(new[] { "after@3" }, log);
    }

    [Fact(DisplayName = "[APIL-172] a periodic timer fires once per elapsed period, at each period's instant")]
    public void A_periodic_timer_fires_once_per_period()
    {
        var time = new ManualTimeProvider();
        var log = new List<string>();
        using var timer = Timer(time, log, "t", Second, Second);

        time.Advance(3 * Second + TimeSpan.FromMilliseconds(500));
        Assert.Equal(new[] { "t@1", "t@2", "t@3" }, log);
        time.Advance(TimeSpan.FromMilliseconds(500));
        Assert.Equal(new[] { "t@1", "t@2", "t@3", "t@4" }, log);
        timer.Dispose();
        time.Advance(10 * Second);

        Assert.Equal(4, log.Count);
    }

    [Fact(DisplayName = "[APIL-172] a timer with an infinite or a zero period fires once however far time advances")]
    public void A_timer_without_a_period_fires_once()
    {
        var time = new ManualTimeProvider();
        var log = new List<string>();
        using var infinite = Timer(time, log, "i", Second, Never);
        using var zero = Timer(time, log, "z", Second, TimeSpan.Zero);

        time.Advance(10 * Second);

        Assert.Equal(new[] { "i@1", "z@1" }, log);
    }

    [Fact(DisplayName = "[APIL-172] a timer created due now fires on the next Advance, even of zero, with its state")]
    public void A_timer_due_now_fires_on_a_zero_advance_with_its_state()
    {
        var time = new ManualTimeProvider();
        var seen = new List<object?>();
        using var timer = time.CreateTimer(seen.Add, "state", TimeSpan.Zero, Never);

        time.Advance(TimeSpan.Zero);
        time.Advance(Second);

        Assert.Equal("state", Assert.Single(seen));
    }

    [Fact(DisplayName = "[APIL-172] a disposed timer refuses Change, by Dispose and by DisposeAsync alike")]
    public async Task A_disposed_timer_refuses_change()
    {
        var time = new ManualTimeProvider();
        var log = new List<string>();
        var disposed = Timer(time, log, "s", Second, Never);
        var disposedAsync = Timer(time, log, "a", Second, Never);

        disposed.Dispose();
        await disposedAsync.DisposeAsync();
        time.Advance(5 * Second);

        Assert.False(disposed.Change(Second, Never));
        Assert.False(disposedAsync.Change(Second, Never));
        Assert.Empty(log);
    }

    [Fact(DisplayName = "[APIL-172] a negative advance, due time or period is refused")]
    public void Negative_spans_are_refused()
    {
        var time = new ManualTimeProvider();
        using var timer = time.CreateTimer(_ => { }, null, Second, Never);
        var negative = TimeSpan.FromSeconds(-1);

        Assert.Throws<ArgumentOutOfRangeException>(() => time.Advance(negative));
        Assert.Throws<ArgumentOutOfRangeException>(() => time.CreateTimer(_ => { }, null, negative, Never));
        Assert.Throws<ArgumentOutOfRangeException>(() => time.CreateTimer(_ => { }, null, Second, negative));
        Assert.Throws<ArgumentOutOfRangeException>(() => timer.Change(negative, Never));
    }

    private static ITimer At(
        ManualTimeProvider time, DateTimeOffset origin, List<string> log, string name, TimeSpan due) =>
        time.CreateTimer(_ => log.Add($"{name}@{(time.GetUtcNow() - origin).TotalSeconds}"), null, due, Never);

    private static ITimer Timer(ManualTimeProvider time, List<string> log, string name, TimeSpan due, TimeSpan period)
    {
        var start = time.GetUtcNow();
        return time.CreateTimer(_ => log.Add($"{name}@{(time.GetUtcNow() - start).TotalSeconds}"), null, due, period);
    }
}
