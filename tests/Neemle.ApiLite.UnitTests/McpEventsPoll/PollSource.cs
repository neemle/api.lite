namespace Neemle.ApiLite.Tests;

internal sealed class PollSource(Func<McpEventRead, McpEventBatch> read) : IMcpEventSource
{
    internal List<McpEventRead> Reads { get; } = [];

    public ValueTask<McpEventOccurrence> PublishAsync(
        McpEventPublication publication, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public ValueTask<McpEventBatch> ReadAsync(McpEventRead asked, CancellationToken cancellationToken = default)
    {
        Reads.Add(asked);
        return ValueTask.FromResult(read(asked));
    }
}
