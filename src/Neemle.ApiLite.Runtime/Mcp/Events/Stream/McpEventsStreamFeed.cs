namespace Neemle.ApiLite;

internal sealed class McpEventsStreamFeed(IMcpEventSource source, McpEventsSubscription subscription)
{
    private bool replaying = true;

    internal McpEventsSubscription Subscription => subscription;

    internal string? Cursor { get; private set; } = subscription.Request.Read.Cursor;

    internal async ValueTask<McpEventBatch> ReadAsync(CancellationToken token)
    {
        var batch = await source.ReadAsync(subscription.Read(Cursor, replaying), token);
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
}
