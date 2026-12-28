using System.Runtime.ExceptionServices;

namespace Neemle.ApiLite;

internal sealed class McpEventsStreamLoop(McpEventsStreamFeed feed, McpEventsStreamWire wire)
{
    private readonly McpEventsSubscription subscription = feed.Subscription;

    private readonly TimeProvider time = wire.Options.TimeProvider;

    private readonly TimeSpan heartbeat = feed.Subscription.Request.Granted(wire.Options);

    private long readFrom;

    private TimeSpan readAfter;

    private long beatFrom;

    private bool failing;

    // The end of the stream is decided. A failure to say so does not bring the stream back.
    private bool over;

    // What the application's denial audit threw at a re-check. It is no failure of the source: it ends the stream, and
    // then leaves the request.
    private ExceptionDispatchInfo? unrecorded;

    // Thrown by the caller of the loop, outside the SSE body: that takes a cancellation for the stream's own end once
    // the client has gone, and the audit's cancellation is not that.
    internal ExceptionDispatchInfo? Unrecorded => unrecorded;

    // The denial audit of a re-check. It runs in the request's scope, so the request lasts until it has returned.
    private Task recorded = Task.CompletedTask;

    private long Quiet => Math.Max(wire.SentAt, beatFrom);

    internal async Task RunAsync(McpEventBatch first, CancellationToken stopping)
    {
        var cursor = feed.ActiveCursor(first);
        if (!await wire.SendAsync(Active(cursor, first.Truncated))) return;
        feed.Passed(cursor);
        try
        {
            await McpStreamEnding.RunAsync(wire.Closed, stopping, ending => OpenAsync(first, ending), CompleteAsync);
        }
        finally
        {
            // However the stream ended, a failed write included.
            await recorded;
        }
    }

    private async Task<bool> OpenAsync(McpEventBatch first, CancellationToken ending)
    {
        var open = await GuardedAsync(() => DeliverAsync(first, ending), ending);
        while (open && !ending.IsCancellationRequested) open = await TurnAsync(ending);
        return open;
    }

    private async Task<bool> TurnAsync(CancellationToken ending)
    {
        await WaitAsync(ending);
        if (Left(readFrom, readAfter) <= TimeSpan.Zero && !await GuardedAsync(() => ReadAsync(ending), ending))
            return false;
        if (Left(Quiet, heartbeat) > TimeSpan.Zero) return true;
        beatFrom = time.GetTimestamp();
        return await GuardedAsync(() => BeatAsync(ending), ending);
    }

    private TimeSpan Left(long since, TimeSpan interval) => interval - time.GetElapsedTime(since);

    private Task WaitAsync(CancellationToken ending)
    {
        var read = Left(readFrom, readAfter);
        var beat = Left(Quiet, heartbeat);
        var wait = read < beat ? read : beat;
        return wait > TimeSpan.Zero
            ? Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling(wait.TotalMilliseconds)), time, ending)
            : Task.CompletedTask;
    }

    private async Task<bool> GuardedAsync(Func<Task<bool>> step, CancellationToken ending)
    {
        try
        {
            return await step();
        }
        catch (McpEventRefusedException refused)
        {
            return await TerminateAsync(McpEventsStreamEnd.Refused(refused.Message));
        }
        catch (Exception)
        {
            ending.ThrowIfCancellationRequested();
            return !over && await FailedAsync();
        }
    }

    private async Task<bool> ReadAsync(CancellationToken ending)
    {
        Schedule(false);
        if (subscription.Changed(out _) is { } changed) return await TerminateAsync(changed);
        var batch = await feed.ReadAsync(ending);
        if (batch.Truncated && !await ActivatedAsync(batch, ending)) return false;
        return await DeliverAsync(batch, ending);
    }

    private Task<bool> BeatAsync(CancellationToken ending) =>
        CheckedAsync(McpEventsStreamFrames.Heartbeat(subscription.Id, feed.Cursor!), ending);

    private ReadOnlyMemory<byte> Active(string cursor, bool truncated) =>
        McpEventsStreamFrames.Active(subscription.Id, cursor, truncated, heartbeat);

    private async Task<bool> ActivatedAsync(McpEventBatch batch, CancellationToken ending)
    {
        var cursor = feed.ActiveCursor(batch);
        if (!await CheckedAsync(Active(cursor, true), ending)) return false;
        feed.Passed(cursor);
        return true;
    }

    private async Task<bool> DeliverAsync(McpEventBatch batch, CancellationToken ending)
    {
        foreach (var occurrence in batch.Events)
        {
            ending.ThrowIfCancellationRequested();
            var frame = Rendered(occurrence);
            var open = frame is { } rendered ? await CheckedAsync(rendered, ending) : await FailedAsync();
            if (!open) return false;
            // A delivered occurrence ends a run of failures.
            failing &= frame is null;
            if (occurrence?.Cursor is { } passed) feed.Passed(passed);
        }

        feed.Delivered(batch);
        // So does a read that answers nothing; a batch of nothing but unusable occurrences does not.
        failing &= batch.Events.Count > 0;
        Schedule(batch.HasMore && batch.Events.Count > 0);
        return true;
    }

    private ReadOnlyMemory<byte>? Rendered(McpEventOccurrence occurrence)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(occurrence.Cursor);
            return McpEventsStreamFrames.Event(subscription.Id, subscription.Type.Name, occurrence);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void Schedule(bool atOnce)
    {
        readFrom = time.GetTimestamp();
        readAfter = atOnce ? TimeSpan.Zero : TimeSpan.FromMilliseconds(wire.Options.EventStreamReadMs);
    }

    private async Task<bool> FailedAsync()
    {
        if (failing) return true;
        failing = true;
        return await wire.SendAsync(McpEventsStreamFrames.Failed(subscription.Id));
    }

    private async Task<bool> CheckedAsync(ReadOnlyMemory<byte> frame, CancellationToken ending)
    {
        McpToolInvocation? unasked = null;
        var end = await subscription.DeniedAsync(
            call =>
            {
                unasked = call;
                return Task.CompletedTask;
            },
            ending).WaitAsync(ending);
        if (unasked is not null) await RecordInTimeAsync(unasked);
        ending.ThrowIfCancellationRequested();
        return end is null ? await wire.SendAsync(frame) : await TerminateAsync(end);
    }

    // The stream waits for the audit no longer than it waits for a blocked write, and then is told that it ends. A
    // caller that leaves does not end the wait.
    private async Task RecordInTimeAsync(McpToolInvocation refused)
    {
        recorded = RecordAsync(refused);
        try
        {
            await recorded.WaitAsync(wire.Options.ProgressWriteTimeout, time);
        }
        catch (TimeoutException)
        {
            // RecordAsync keeps what the audit throws, so this is the wait's own end. RunAsync awaits the audit.
        }
    }

    private async Task RecordAsync(McpToolInvocation refused)
    {
        try
        {
            await McpEventsAccess.HandOverAsync(refused);
        }
        catch (Exception failure)
        {
            unrecorded = ExceptionDispatchInfo.Capture(failure);
        }
    }

    private async Task<bool> TerminateAsync(McpEventsStreamEnd end)
    {
        over = true;
        if (await wire.SendAsync(McpEventsStreamFrames.Terminated(subscription.Id, end))) await CompleteAsync();
        return false;
    }

    private Task<bool> CompleteAsync() => wire.SendAsync(McpListenFrames.Completed(subscription.Id));
}
