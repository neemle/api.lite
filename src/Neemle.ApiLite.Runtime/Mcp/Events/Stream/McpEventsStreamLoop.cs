namespace Neemle.ApiLite;

internal sealed class McpEventsStreamLoop(McpEventsStreamFeed feed, McpEventsStreamWire wire)
{
    private readonly McpEventsSubscription subscription = feed.Subscription;

    private readonly TimeProvider time = wire.Options.TimeProvider;

    private readonly TimeSpan heartbeat = feed.Subscription.Request.Granted(wire.Options);

    private long readFrom;

    private TimeSpan readAfter;

    private bool failing;

    internal async Task RunAsync(McpEventsStreamBatch first, CancellationToken stopping)
    {
        if (!await wire.SendAsync(Active(first))) return;
        await McpStreamEnding.RunAsync(wire.Closed, stopping, ending => OpenAsync(first, ending), CompleteAsync);
    }

    private async Task<bool> OpenAsync(McpEventsStreamBatch first, CancellationToken ending)
    {
        var open = await DeliverAsync(first);
        while (open && !ending.IsCancellationRequested) open = await TurnAsync(ending);
        return open;
    }

    private async Task<bool> TurnAsync(CancellationToken ending)
    {
        await WaitAsync(ending);
        if (Left(readFrom, readAfter) <= TimeSpan.Zero && !await ReadAsync(ending)) return false;
        return Left(wire.SentAt, heartbeat) > TimeSpan.Zero
            || await CheckedAsync(McpEventsStreamFrames.Heartbeat(subscription.Id, feed.Cursor!));
    }

    private TimeSpan Left(long since, TimeSpan interval) => interval - time.GetElapsedTime(since);

    private Task WaitAsync(CancellationToken ending)
    {
        var read = Left(readFrom, readAfter);
        var beat = Left(wire.SentAt, heartbeat);
        var wait = read < beat ? read : beat;
        return wait > TimeSpan.Zero
            ? Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling(wait.TotalMilliseconds)), time, ending)
            : Task.CompletedTask;
    }

    private async Task<bool> ReadAsync(CancellationToken ending)
    {
        if (subscription.Changed(out _) is { } changed) return await TerminateAsync(changed);
        McpEventsStreamBatch batch;
        try
        {
            batch = await feed.ReadAsync(ending);
        }
        catch (McpEventRefusedException refused)
        {
            return await TerminateAsync(McpEventsStreamEnd.Refused(refused.Message));
        }
        catch (Exception)
        {
            ending.ThrowIfCancellationRequested();
            return await FailedAsync();
        }

        failing = false;
        if (batch.Truncated && !await CheckedAsync(Active(batch))) return false;
        return await DeliverAsync(batch);
    }

    private ReadOnlyMemory<byte> Active(McpEventsStreamBatch batch) =>
        McpEventsStreamFrames.Active(subscription.Id, feed.Activate(batch), batch.Truncated, heartbeat);

    private async Task<bool> DeliverAsync(McpEventsStreamBatch batch)
    {
        foreach (var (frame, cursor) in batch.Events)
        {
            if (!await CheckedAsync(frame)) return false;
            feed.Passed(cursor);
        }

        feed.Passed(batch.Cursor);
        Schedule(batch.HasMore && batch.Events.Count > 0);
        return true;
    }

    private void Schedule(bool atOnce)
    {
        readFrom = time.GetTimestamp();
        readAfter = atOnce ? TimeSpan.Zero : TimeSpan.FromMilliseconds(wire.Options.EventStreamReadMs);
    }

    private async Task<bool> FailedAsync()
    {
        Schedule(false);
        if (failing) return true;
        failing = true;
        return await wire.SendAsync(McpEventsStreamFrames.Failed(subscription.Id));
    }

    private async Task<bool> CheckedAsync(ReadOnlyMemory<byte> frame) =>
        await subscription.DeniedAsync(wire.Closed) is { } end
            ? await TerminateAsync(end)
            : await wire.SendAsync(frame);

    private async Task<bool> TerminateAsync(McpEventsStreamEnd end)
    {
        if (await wire.SendAsync(McpEventsStreamFrames.Terminated(subscription.Id, end))) await CompleteAsync();
        return false;
    }

    private Task<bool> CompleteAsync() => wire.SendAsync(McpListenFrames.Completed(subscription.Id));
}
