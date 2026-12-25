namespace Neemle.ApiLite;

internal static class McpStreamEnding
{
    internal static async Task RunAsync(
        CancellationToken closed, CancellationToken stopping, Func<CancellationToken, Task<bool>> serve,
        Func<Task> complete)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(closed, stopping);
        var open = true;
        try
        {
            open = await serve(ending.Token);
        }
        catch (OperationCanceledException) when (ending.IsCancellationRequested)
        {
        }

        if (open && !closed.IsCancellationRequested) await complete();
    }
}
