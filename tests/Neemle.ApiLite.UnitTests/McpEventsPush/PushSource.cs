using System.Text.Json;

namespace Neemle.ApiLite.Tests;

internal sealed class PushSource : IMcpEventSource
{
    private readonly List<McpEventRead> reads = [];

    internal Func<int, McpEventRead, CancellationToken, ValueTask<McpEventBatch>> Answer { get; set; } =
        (_, _, _) => ValueTask.FromResult(Batch("c0"));

    internal McpEventRead[] Reads
    {
        get
        {
            lock (reads) return [.. reads];
        }
    }

    internal static McpEventBatch Batch(string cursor, params McpEventOccurrence[] events) =>
        new(events, cursor, false, false);

    internal static McpEventOccurrence Occurrence(string id, string cursor, string data = "{}") =>
        new(id, PushRig.Orders, DateTimeOffset.UnixEpoch, EventSourceRig.Json(data), cursor);

    public ValueTask<McpEventOccurrence> PublishAsync(
        McpEventPublication publication, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public ValueTask<McpEventBatch> ReadAsync(McpEventRead read, CancellationToken cancellationToken = default)
    {
        int number;
        lock (reads)
        {
            reads.Add(read);
            number = reads.Count;
        }

        return Answer(number, read, cancellationToken);
    }
}
