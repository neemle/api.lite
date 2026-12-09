namespace Neemle.ApiLite;

// The default registry: in process, no package, no reflection. A writer reads the current snapshot, validates its
// changes against it, and publishes the result only if that snapshot is still the current one; otherwise it reads the
// new current snapshot and validates again, so two writers can never both be admitted on the strength of a state that
// one of them has already changed. The base catalogue is read through a delegate at each attempt, so a host whose
// generated catalogue is itself a property is always checked against the catalogue it serves.
public sealed class InMemoryMcpToolRegistry : IMcpToolRegistry
{
    private readonly Func<IReadOnlyList<McpToolSpec>> baseCatalogue;
    private readonly Func<bool>? authorizerRegistered;
    private readonly IMcpChangeSignal? signal;
    private McpToolSnapshot state = McpToolSnapshot.Empty;

    public InMemoryMcpToolRegistry(
        Func<IReadOnlyList<McpToolSpec>> baseCatalogue, Func<bool>? authorizerRegistered = null)
    {
        ArgumentNullException.ThrowIfNull(baseCatalogue);
        this.baseCatalogue = baseCatalogue;
        this.authorizerRegistered = authorizerRegistered;
    }

    // The same registry that tells a signal after each applied change (see IMcpChangeSignal); the constructor above
    // tells none.
    public InMemoryMcpToolRegistry(
        Func<IReadOnlyList<McpToolSpec>> baseCatalogue, Func<bool>? authorizerRegistered, IMcpChangeSignal signal)
        : this(baseCatalogue, authorizerRegistered)
    {
        ArgumentNullException.ThrowIfNull(signal);
        this.signal = signal;
    }

    public long Version => Volatile.Read(ref state).Version;

    // Null in production. A test sets it to stop a writer between its validation and its publication, which is how
    // two writers are interleaved without relying on thread timing.
    internal Action? BeforePublish { get; set; }

    public McpToolSnapshot Snapshot() => Volatile.Read(ref state);

    public long Add(McpRuntimeTool tool) => Apply([McpToolChange.Add(tool)]);

    public long Replace(McpRuntimeTool tool) => Apply([McpToolChange.Replace(tool)]);

    public long Remove(string name) => Apply([McpToolChange.Remove(name)]);

    public long Apply(IReadOnlyList<McpToolChange> batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        // Copied once, here, and validated and published from the copy: a caller that edits its list or its tools
        // meanwhile changes neither what was checked nor what is published, on any attempt.
        var changes = batch.Select(x => x?.Owned()!).ToArray();
        McpGateStartup.Require(changes, authorizerRegistered);
        while (true)
        {
            var current = Volatile.Read(ref state);
            var names = baseCatalogue().Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
            var next = McpOverlayDraft.Next(current, changes, names);
            // A batch that leaves the snapshot as it was (an empty one) changes nothing and signals nothing.
            if (ReferenceEquals(next, current)) return current.Version;
            BeforePublish?.Invoke();
            if (!ReferenceEquals(Interlocked.CompareExchange(ref state, next, current), current)) continue;
            // The one signal of this batch, after the swap and only for the attempt that won it.
            signal?.Publish(McpSignalKind.ToolsChanged);
            return next.Version;
        }
    }
}
