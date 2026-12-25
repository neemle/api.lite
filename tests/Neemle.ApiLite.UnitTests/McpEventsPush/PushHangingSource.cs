namespace Neemle.ApiLite.Tests;

internal sealed class PushHangingSource(int answered) : IMcpEventSource
{
    private readonly PollSource answers = new(_ => PushRig.Batch("c"));

    internal TaskCompletionSource Hanging { get; } = new();

    public ValueTask<McpEventOccurrence> PublishAsync(
        McpEventPublication publication, CancellationToken cancellationToken = default) =>
        answers.PublishAsync(publication, cancellationToken);

    public async ValueTask<McpEventBatch> ReadAsync(McpEventRead read, CancellationToken cancellationToken = default)
    {
        if (answers.Reads.Count < answered) return await answers.ReadAsync(read, cancellationToken);
        Hanging.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        throw new InvalidOperationException("a read ends only by its token");
    }
}
