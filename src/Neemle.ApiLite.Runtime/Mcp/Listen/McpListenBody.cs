using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal sealed class McpListenBody(
    McpOptions options, McpStreamBudget budget, McpListenRegistry registry, McpListenSubscription subscription,
    Task<bool> accepted) : IMcpStreamBody
{
    internal const int RefusedCode = -32000;

    internal const string RefusedText = "Too many open streams";

    internal const string RetryAfterSeconds = "5";

    public async Task WriteAsync(HttpContext context)
    {
        using var lease = budget.TryAcquire(subscription.Caller.UserId ?? "");
        if (lease is null)
        {
            await RefuseAsync(context);
            return;
        }

        var aborted = context.RequestAborted;
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(aborted, subscription.Dropped);
        context.RequestAborted = ended.Token;
        try
        {
            await new McpSseBody(options, writer => ServeAsync(writer, lease)).WriteAsync(context);
        }
        finally
        {
            context.RequestAborted = aborted;
        }

        if (subscription.Dropped.IsCancellationRequested) context.Abort();
    }

    private Task RefuseAsync(HttpContext context)
    {
        context.Response.Headers.RetryAfter = RetryAfterSeconds;
        var error = McpWire.RpcError(subscription.Id, RefusedCode, RefusedText);
        return McpEraResult.Json(StatusCodes.Status503ServiceUnavailable, error).ExecuteAsync(context);
    }

    private async Task<bool> AcceptedAsync(McpSseWriter writer)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(writer.Closed, registry.Stopping);
        try
        {
            return await accepted.WaitAsync(ending.Token);
        }
        catch (OperationCanceledException) when (ending.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task ServeAsync(McpSseWriter writer, McpStreamLease lease)
    {
        if (subscription.ToolsListChanged && !await AcceptedAsync(writer)) subscription.Decline();
        var changesSeen = registry.Changes;
        var acknowledged = McpListenFrames.Acknowledged(subscription.Id, subscription.ToolsListChanged);
        if (!await writer.WriteMessageAsync(acknowledged)) return;
        registry.Add(subscription, changesSeen);
        try
        {
            await ForwardAsync(writer);
        }
        finally
        {
            lease.Dispose();
            registry.Remove(subscription);
        }
    }

    private async Task ForwardAsync(McpSseWriter writer)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(writer.Closed, registry.Stopping);
        try
        {
            var sent = true;
            while (sent) sent = await writer.WriteMessageAsync(await subscription.NextAsync(ending.Token));
        }
        catch (OperationCanceledException) when (ending.IsCancellationRequested)
        {
        }

        if (!writer.Closed.IsCancellationRequested)
            await writer.WriteMessageAsync(McpListenFrames.Completed(subscription.Id));
    }
}
