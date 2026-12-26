namespace Neemle.ApiLite;

internal sealed class McpAnnouncement<T>
{
    private TaskCompletionSource<T> next = Pending();

    internal Task<T> Next => next.Task;

    internal TaskCompletionSource<T> Take()
    {
        var current = next;
        next = Pending();
        return current;
    }

    private static TaskCompletionSource<T> Pending() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
