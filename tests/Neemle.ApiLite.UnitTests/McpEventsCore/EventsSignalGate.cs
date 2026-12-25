namespace Neemle.ApiLite.Tests;

internal sealed class EventsSignalGate : IDisposable
{
    private readonly TaskCompletionSource entered = new();
    private readonly TaskCompletionSource release = new();
    private readonly List<McpSignalKind> seen = [];
    private readonly IDisposable subscription;
    private int calls;

    internal EventsSignalGate(InMemoryMcpChangeSignal signal, int expected)
    {
        Done = new TaskCompletionSource();
        subscription = signal.Subscribe(kind =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                entered.TrySetResult();
                release.Task.Wait();
            }

            lock (seen) seen.Add(kind);
            if (seen.Count == expected) Done.TrySetResult();
        });
    }

    internal TaskCompletionSource Done { get; }

    internal Task Entered => entered.Task;

    internal IReadOnlyList<McpSignalKind> Seen
    {
        get
        {
            lock (seen) return [.. seen];
        }
    }

    internal void Release() => release.TrySetResult();

    public void Dispose()
    {
        release.TrySetResult();
        subscription.Dispose();
    }
}
