using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal sealed class McpListenBody(
    McpOptions options, McpStreamBudget budget, McpListenRegistry registry, McpListenSubscription subscription,
    Task<bool> accepted) : IMcpStreamBody
{
    internal const int RefusedCode = -32000;

    internal const string RefusedText = "Too many open streams";

    internal const string RetryAfterSeconds = "5";

    public Task WriteAsync(HttpContext context) =>
        McpStreamSlot.LeasedAsync(
            context, budget, subscription.Caller, () => Full(subscription.Id), lease => ListenAsync(context, lease));

    private async Task ListenAsync(HttpContext context, McpStreamLease lease)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, subscription.Dropped);
        await new McpSseBody(options, writer => ServeAsync(writer, lease)).WriteUntilAsync(context, ended.Token);

        if (subscription.Dropped.IsCancellationRequested) context.Abort();
    }

    internal static IResult Full(string id) => McpEraResult.Json(
        StatusCodes.Status503ServiceUnavailable, McpWire.RpcError(id, RefusedCode, RefusedText));

    private Task<bool> AcceptedAsync(McpSseWriter writer) =>
        McpStreamEnding.UntilAsync(writer.Closed, registry.Stopping, accepted.WaitAsync, false);

    private async Task ServeAsync(McpSseWriter writer, McpStreamLease lease)
    {
        var wanted = subscription.ToolsListChanged || subscription.EventsListChanged;
        if (wanted && !await AcceptedAsync(writer)) subscription.Decline();
        var changesSeen = registry.Changes;
        var acknowledged = McpListenFrames.Acknowledged(
            subscription.Id, subscription.ToolsListChanged, subscription.EventsListChanged);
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

    private Task ForwardAsync(McpSseWriter writer) => McpStreamEnding.RunAsync(
        writer.Closed, registry.Stopping, ending => DrainAsync(writer, ending),
        () => writer.WriteMessageAsync(McpListenFrames.Completed(subscription.Id)));

    private async Task<bool> DrainAsync(McpSseWriter writer, CancellationToken ending)
    {
        var sent = true;
        while (sent) sent = await writer.WriteMessageAsync(await subscription.NextAsync(ending));
        return true;
    }
}
