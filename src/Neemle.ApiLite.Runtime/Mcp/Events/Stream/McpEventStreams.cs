namespace Neemle.ApiLite;

internal sealed class McpEventStreams
{
    private readonly Lock gate = new();

    private readonly HashSet<TaskCompletionSource> open = [];

    private TaskCompletionSource<Task> added = Announcement();

    internal int Count
    {
        get
        {
            lock (gate) return open.Count;
        }
    }

    internal Task<Task> NextAdded
    {
        get
        {
            lock (gate) return added.Task;
        }
    }

    internal TaskCompletionSource Add()
    {
        var stream = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<Task> announced;
        lock (gate)
        {
            open.Add(stream);
            announced = added;
            added = Announcement();
        }

        announced.SetResult(stream.Task);
        return stream;
    }

    internal void Remove(TaskCompletionSource stream)
    {
        lock (gate) open.Remove(stream);
        stream.SetResult();
    }

    private static TaskCompletionSource<Task> Announcement() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
