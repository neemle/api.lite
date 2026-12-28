namespace Neemle.ApiLite.Tests;

public sealed class ManualTimeProvider : TimeProvider
{
    private static readonly DateTimeOffset DefaultStart = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly object _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private readonly DateTimeOffset _start;
    private long _elapsed;

    public ManualTimeProvider() : this(DefaultStart)
    {
    }

    public ManualTimeProvider(DateTimeOffset start) => _start = start.ToUniversalTime();

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    // The timers that have a due time: what is waiting on this clock.
    internal int Armed
    {
        get
        {
            lock (_gate) return _timers.Count(t => t.Due is not null);
        }
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate) return _start.AddTicks(_elapsed);
    }

    public override long GetTimestamp()
    {
        lock (_gate) return _elapsed;
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var due = Ticks(dueTime, nameof(dueTime));
        var every = Ticks(period, nameof(period));
        var timer = new ManualTimer(this, callback, state);
        lock (_gate)
        {
            _timers.Add(timer);
            Schedule(timer, due, every);
        }

        return timer;
    }

    public void Advance(TimeSpan span)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(span, TimeSpan.Zero);
        long target;
        lock (_gate) target = _elapsed + span.Ticks;
        while (TryFireNext(target))
        {
        }

        lock (_gate) _elapsed = target;
    }

    internal bool Rearm(ManualTimer timer, TimeSpan dueTime, TimeSpan period)
    {
        var due = Ticks(dueTime, nameof(dueTime));
        var every = Ticks(period, nameof(period));
        lock (_gate)
        {
            if (!_timers.Contains(timer)) return false;
            Schedule(timer, due, every);
            return true;
        }
    }

    internal void Remove(ManualTimer timer)
    {
        lock (_gate) _timers.Remove(timer);
    }

    private bool TryFireNext(long target)
    {
        ManualTimer? next;
        lock (_gate)
        {
            next = _timers.Where(t => t.Due <= target).MinBy(t => t.Due);
            if (next is null) return false;
            _elapsed = next.Due!.Value;
            next.Due = next.Period > 0 ? next.Due + next.Period : null;
        }

        next.Fire();
        return true;
    }

    private void Schedule(ManualTimer timer, long due, long every)
    {
        timer.Due = due < 0 ? null : _elapsed + due;
        timer.Period = Math.Max(every, 0);
    }

    private static long Ticks(TimeSpan value, string name)
    {
        if (value == Timeout.InfiniteTimeSpan) return -1;
        return value < TimeSpan.Zero ? throw new ArgumentOutOfRangeException(name) : value.Ticks;
    }
}
