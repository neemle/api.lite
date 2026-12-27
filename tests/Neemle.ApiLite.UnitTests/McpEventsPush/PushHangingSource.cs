namespace Neemle.ApiLite.Tests;

internal sealed class PushHangingSource(int answered) : IMcpEventSource
{
    private readonly PollSource answers = new(_ => PushRig.Batch("c"));

    internal TaskCompletionSource Hanging { get; } = new();

    internal bool OwnFailure { get; init; }

    public ValueTask<McpEventOccurrence> PublishAsync(
        McpEventPublication publication, CancellationToken cancellationToken = default) =>
        answers.PublishAsync(publication, cancellationToken);

    public async ValueTask<McpEventBatch> ReadAsync(McpEventRead read, CancellationToken cancellationToken = default)
    {
        if (answers.Reads.Count < answered) return await answers.ReadAsync(read, cancellationToken);
        Hanging.TrySetResult();
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
        catch (OperationCanceledException) when (OwnFailure)
        {
            throw new IOException("the read was cancelled");
        }

        throw new InvalidOperationException("a read ends only by its token");
    }
}
