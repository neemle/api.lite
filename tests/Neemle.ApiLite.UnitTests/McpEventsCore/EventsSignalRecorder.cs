namespace Neemle.ApiLite.Tests;

internal sealed class EventsSignalRecorder : IMcpChangeSignal
{
    private readonly List<McpSignalKind> published = [];

    internal IReadOnlyList<McpSignalKind> Published
    {
        get
        {
            lock (published) return [.. published];
        }
    }

    public void Publish(McpSignalKind kind)
    {
        lock (published) published.Add(kind);
    }

    public IDisposable Subscribe(Action<McpSignalKind> handler) => throw new NotSupportedException();
}
