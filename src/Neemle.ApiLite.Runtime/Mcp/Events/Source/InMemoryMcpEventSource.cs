using System.Buffers.Binary;

namespace Neemle.ApiLite;

/// <summary>
/// The default event source: a bounded ring of occurrences per event type, held by this instance. Another instance or
/// a restart holds other rings, also under the same cursor key; several instances need a source of the host's own.
/// </summary>
/// <remarks>
/// When the clock reads earlier than it did for the occurrence before of the same event type, the new occurrence takes
/// that one's time.
/// </remarks>
public sealed class InMemoryMcpEventSource : IMcpEventSource
{
    private const int KeyBytes = 32;
    private const int IdBytes = 16;
    private const long PositionBits = long.MaxValue >> 1;

    private readonly Lock gate = new();
    private readonly Dictionary<string, McpEventRing> rings = new(McpEventNames.Comparer);
    private readonly McpRandomSource random;
    private readonly TimeProvider time;
    private readonly McpEventRules rules;
    private readonly int capacity;
    private readonly long start;

    /// <summary>Makes a source with the event settings the options hold now.</summary>
    public InMemoryMcpEventSource(McpOptions options) : this(options, McpRandomSource.Default)
    {
    }

    internal InMemoryMcpEventSource(McpOptions options, McpRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(random);
        this.random = random;
        time = options.TimeProvider;
        rules = new McpEventRules(options);
        capacity = options.EventRingCapacity;
        var key = options.EventCursorKey;
        Cursors = new McpEventCursor(key.IsEmpty ? Draw(KeyBytes) : key.ToArray());
        start = BinaryPrimitives.ReadInt64BigEndian(Draw(sizeof(long))) & PositionBits;
    }

    internal McpEventCursor Cursors { get; }

    internal int RingCount
    {
        get
        {
            lock (gate) return rings.Count;
        }
    }

    /// <inheritdoc />
    public ValueTask<McpEventOccurrence> PublishAsync(
        McpEventPublication publication, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(publication);
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Publish(publication));
    }

    /// <inheritdoc />
    public ValueTask<McpEventBatch> ReadAsync(McpEventRead read, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(read);
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Read(read));
    }

    private McpEventOccurrence Publish(McpEventPublication publication)
    {
        rules.Name(publication.Name);
        var arguments = rules.Arguments(publication.Arguments);
        var data = rules.Data(publication.Name, publication.Data);
        var id = publication.EventId is { } given ? rules.EventId(given) : NewEventId();
        var draft = new McpEventRingEntry(id, publication.Name, data, arguments);
        return Occurrence(Store(draft), publication.Name);
    }

    private McpEventBatch Read(McpEventRead read)
    {
        rules.Name(read.Name);
        var arguments = rules.Arguments(read.Arguments);
        var max = rules.MaxEvents(read.MaxEvents);
        var maxAge = rules.MaxAge(read.MaxAge);
        long? asked = read.Cursor is null ? null : Position(read.Cursor, read.Name);
        var now = time.GetUtcNow();
        var (matching, head, lost) = Held(read.Name, asked, entry => entry.Arguments == arguments);
        var found = matching.FindAll(entry => now - entry.Timestamp <= maxAge);
        var events = found.Take(max).Select(entry => Occurrence(entry, read.Name)).ToArray();
        var hasMore = found.Count > max;
        var next = Cursors.Write(read.Name, hasMore ? found[max - 1].Position : head);
        return new McpEventBatch(events, next, lost || found.Count < matching.Count, hasMore);
    }

    private long Position(string cursor, string name) => Cursors.TryRead(cursor, name, out var position)
        ? position
        : throw McpEventRefusedException.Invalid("cursor");

    private McpEventRingEntry Store(McpEventRingEntry draft)
    {
        lock (gate)
        {
            if (!rings.TryGetValue(draft.Name, out var ring))
                rings.Add(draft.Name, ring = new McpEventRing(start));
            return ring.Add(draft, time.GetUtcNow(), capacity);
        }
    }

    private (List<McpEventRingEntry> Matching, long Head, bool Lost) Held(
        string name, long? asked, Func<McpEventRingEntry, bool> matches)
    {
        lock (gate)
        {
            var ring = rings.GetValueOrDefault(name) ?? new McpEventRing(start);
            var after = asked ?? ring.Head;
            if (after > ring.Head) throw McpEventRefusedException.Invalid("cursor");
            return (ring.After(after, matches), ring.Head, ring.Lost(after));
        }
    }

    private McpEventOccurrence Occurrence(McpEventRingEntry entry, string name) =>
        new(entry.EventId, entry.Name, entry.Timestamp, entry.Data, Cursors.Write(name, entry.Position));

    private string NewEventId() => "evt_" + McpBase64Url.Encode(Draw(IdBytes));

    private byte[] Draw(int count)
    {
        var bytes = new byte[count];
        random.Fill(bytes);
        return bytes;
    }
}
