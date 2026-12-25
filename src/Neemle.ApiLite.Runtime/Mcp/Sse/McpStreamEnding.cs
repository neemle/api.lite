namespace Neemle.ApiLite;

internal static class McpStreamEnding
{
    internal static async Task RunAsync(
        CancellationToken closed, CancellationToken stopping, Func<CancellationToken, Task<bool>> serve,
        Func<Task> complete)
    {
        if (await UntilAsync(closed, stopping, serve, true) && !closed.IsCancellationRequested) await complete();
    }

    internal static async Task<T> UntilAsync<T>(
        CancellationToken closed, CancellationToken stopping, Func<CancellationToken, Task<T>> serve, T ended)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(closed, stopping);
        try
        {
            return await serve(ending.Token);
        }
        catch (OperationCanceledException) when (ending.IsCancellationRequested)
        {
            return ended;
        }
    }
}
