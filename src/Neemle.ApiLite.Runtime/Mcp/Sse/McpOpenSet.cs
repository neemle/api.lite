namespace Neemle.ApiLite;

internal sealed class McpOpenSet<T>
{
    private readonly Lock gate = new();

    private readonly HashSet<T> open = [];

    private readonly McpAnnouncement<T> added = new();

    internal Task<T> NextAdded
    {
        get
        {
            lock (gate) return added.Next;
        }
    }

    internal TResult Read<TResult>(Func<IReadOnlyCollection<T>, TResult> read)
    {
        lock (gate) return read(open);
    }

    internal void Add(T item, Func<Action?>? joined = null)
    {
        TaskCompletionSource<T> announced;
        Action? then;
        lock (gate)
        {
            open.Add(item);
            then = joined?.Invoke();
            announced = added.Take();
        }

        then?.Invoke();
        announced.SetResult(item);
    }

    internal void Remove(T item)
    {
        lock (gate) open.Remove(item);
    }
}
