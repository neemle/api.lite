namespace Neemle.ApiLite;

internal sealed class McpEventsStreamFeed(IMcpEventSource source, McpEventsSubscription subscription)
{
    private bool replaying = true;

    internal McpEventsSubscription Subscription => subscription;

    internal string? Cursor { get; private set; } = subscription.Request.Read.Cursor;

    internal async ValueTask<McpEventsStreamBatch> ReadAsync(CancellationToken token)
    {
        var batch = Rendered(await source.ReadAsync(subscription.Read(Cursor, replaying), token));
        replaying &= batch.HasMore;
        return batch;
    }

    internal string Activate(McpEventsStreamBatch batch) =>
        Cursor = batch.Events.Count == 0 ? batch.Cursor : Cursor ?? batch.Cursor;

    internal void Passed(string cursor) => Cursor = cursor;

    private McpEventsStreamBatch Rendered(McpEventBatch batch) => new(
        batch.Cursor, batch.Truncated, batch.HasMore,
        [.. batch.Events.Select(x =>
            (McpEventsStreamFrames.Event(subscription.Id, subscription.Type.Name, x), x.Cursor))]);
}
