namespace Neemle.ApiLite;

internal sealed class McpEventStreams
{
    private readonly McpOpenSet<Task> open = new();

    internal int Count => open.Read(streams => streams.Count);

    internal Task<Task> NextAdded => open.NextAdded;

    internal TaskCompletionSource Add()
    {
        var stream = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        open.Add(stream.Task);
        return stream;
    }

    internal void Remove(TaskCompletionSource stream)
    {
        open.Remove(stream.Task);
        stream.SetResult();
    }
}
