namespace Neemle.ApiLite;

internal static class McpBoundedWrite
{
    internal static async Task<bool> RunAsync(
        Func<Task<bool>> start, TimeSpan limit, TimeProvider time, Func<Task> cut)
    {
        using var watch = new CancellationTokenSource();
        var expired = Task.Delay(limit, time, watch.Token);
        var write = StartedAsync(start);
        if (await Task.WhenAny(write, expired) == write)
        {
            await watch.CancelAsync();
            return await write;
        }

        await cut();
        return false;
    }

    // A start that throws ends as a failed write, so the deadline timer is cancelled for it too.
    private static async Task<bool> StartedAsync(Func<Task<bool>> start) => await start();
}
