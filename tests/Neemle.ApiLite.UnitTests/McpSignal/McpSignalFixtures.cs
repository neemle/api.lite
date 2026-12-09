namespace Neemle.ApiLite.Tests;

// A signal the tests own: it records each publication together with what the probe read at that moment, and calls no
// subscriber, so a test reads "what was the registry's Version when the signal was published" without any timing.
internal sealed class RecordingSignal(Func<long> probe) : IMcpChangeSignal
{
    private readonly List<(McpSignalKind Kind, long Probed)> published = [];

    internal IReadOnlyList<(McpSignalKind Kind, long Probed)> Published
    {
        get
        {
            lock (published) return [.. published];
        }
    }

    public void Publish(McpSignalKind kind)
    {
        var probed = probe();
        lock (published) published.Add((kind, probed));
    }

    public IDisposable Subscribe(Action<McpSignalKind> handler) => throw new NotSupportedException();
}
