namespace Neemle.ApiLite;

/// <summary>
/// The events of the host's event types: the host publishes into it, the library reads from it. A member it refuses
/// is reported with <see cref="McpEventRefusedException"/>. Authorizing a caller is not the source's part.
/// </summary>
/// <remarks>
/// The occurrences of one event type follow each other in the order they were published, and their timestamps do not
/// decrease in cursor order. A webhook replay relies on it: its age limit ends when its position first moves.
/// </remarks>
public interface IMcpEventSource
{
    /// <summary>Stores one occurrence under the subscription arguments it belongs to.</summary>
    ValueTask<McpEventOccurrence> PublishAsync(
        McpEventPublication publication, CancellationToken cancellationToken = default);

    /// <summary>Reads the occurrences of one event type and argument set that follow a cursor.</summary>
    ValueTask<McpEventBatch> ReadAsync(McpEventRead read, CancellationToken cancellationToken = default);
}
