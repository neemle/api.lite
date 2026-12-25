namespace Neemle.ApiLite;

internal sealed class McpEventsStreamFeed(
    IMcpEventSource source, McpEventsSubscription subscription, McpOptions options)
{
    private bool replaying = true;

    private long? opened;

    internal McpEventsSubscription Subscription => subscription;

    internal string? Cursor { get; private set; } = subscription.Request.Read.Cursor;

    internal async ValueTask<McpEventBatch> ReadAsync(CancellationToken token)
    {
        // A source is not bound to heed its token, so the wait does.
        var batch = await source.ReadAsync(subscription.Read(Cursor, MaxAge()), token).AsTask().WaitAsync(token);
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(batch.Events);
        ArgumentNullException.ThrowIfNull(batch.Cursor);
        return batch;
    }

    internal string ActiveCursor(McpEventBatch batch) =>
        batch.Events.Count == 0 ? batch.Cursor : Cursor ?? batch.Cursor;

    internal void Passed(string cursor) => Cursor = cursor;

    internal void Delivered(McpEventBatch batch)
    {
        Passed(batch.Cursor);
        replaying &= batch.HasMore;
    }

    // maxAgeMs limits the replay, which is what was young enough when the stream opened: while it pages on, the limit
    // grows by the time passed since the first read, up to EventMaxAgeMsBound. An age over the bound stays as asked.
    private TimeSpan? MaxAge()
    {
        if (!replaying || subscription.Request.Read.MaxAgeMs is not { } asked) return null;
        var now = options.TimeProvider.GetTimestamp();
        var age = TimeSpan.FromMilliseconds(asked);
        var grown = age + options.TimeProvider.GetElapsedTime(opened ??= now, now);
        var bound = TimeSpan.FromMilliseconds(options.EventMaxAgeMsBound);
        return TimeSpan.FromTicks(Math.Max(age.Ticks, Math.Min(grown.Ticks, bound.Ticks)));
    }
}
