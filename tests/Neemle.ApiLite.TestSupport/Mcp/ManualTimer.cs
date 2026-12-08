namespace Neemle.ApiLite.Tests;

internal sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
{
    internal long? Due { get; set; }

    internal long Period { get; set; }

    internal void Fire() => callback(state);

    public bool Change(TimeSpan dueTime, TimeSpan period) => owner.Rearm(this, dueTime, period);

    public void Dispose() => owner.Remove(this);

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
