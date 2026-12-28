using System.Runtime.ExceptionServices;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal sealed class McpEventsStreamBody(McpEventsSubscription subscription) : IMcpStreamBody
{
    internal const int ExhaustedCode = -32025;

    internal const string ExhaustedText = "ResourceExhausted";

    private readonly IServiceProvider services = subscription.Services;

    private readonly McpOptions options = subscription.Services.GetRequiredService<ApiLiteOptions>().Mcp;

    // What the application's denial audit threw at a re-check. It leaves the request, however the stream ended.
    private ExceptionDispatchInfo? unrecorded;

    public Task WriteAsync(HttpContext context) => McpStreamSlot.LeasedAsync(
        context, services.GetRequiredService<McpStreamBudget>(), subscription.Call.Caller, Full,
        lease => OpenAsync(context, lease));

    private async Task OpenAsync(HttpContext context, McpStreamLease lease)
    {
        var stopping = services.GetRequiredService<McpListenRegistry>().Stopping;
        McpEventsStreamFeed? feed = null;
        McpEventBatch? first = null;
        var call = subscription.Call;
        async Task<IResult> ReadFirstAsync()
        {
            feed = new McpEventsStreamFeed(services.GetRequiredService<IMcpEventSource>(), subscription, options);
            first = await FirstAsync(feed, context.RequestAborted, stopping);
            return first is null ? Ended() : Results.Empty;
        }

        var answer = await McpEventsAccess.RefusingAsync(call, () => McpEventsAccess.ReadingAsync(call, ReadFirstAsync));
        await answer.ExecuteAsync(context);
        if (first is not { } batch) return;
        await StreamAsync(context, wire => ServeAsync(wire, feed!, lease, batch));
    }

    private static async Task<McpEventBatch?> FirstAsync(
        McpEventsStreamFeed feed, CancellationToken aborted, CancellationToken stopping)
    {
        using var opening = CancellationTokenSource.CreateLinkedTokenSource(aborted, stopping);
        try
        {
            return await feed.ReadAsync(opening.Token);
        }
        catch (Exception) when (stopping.IsCancellationRequested)
        {
            aborted.ThrowIfCancellationRequested();
            return null;
        }
    }

    private IResult Ended() => McpEraResult.Json(
        StatusCodes.Status200OK, Encoding.UTF8.GetString(McpListenFrames.Completed(subscription.Id).Span));

    private IResult Full() => McpEventsPollAnswer.DataError(
        subscription.Id, StatusCodes.Status503ServiceUnavailable, ExhaustedCode, ExhaustedText, writer =>
        {
            writer.WriteString("limit", "streams");
            writer.WriteNumber("max", options.MaxStreams);
        });

    private async Task StreamAsync(HttpContext context, Func<McpEventsStreamWire, Task> serve)
    {
        using var cut = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        var body = new McpSseBody(
            options, writer => serve(new McpEventsStreamWire(writer, context, cut, options)),
            () => McpEventsStreamWire.CutAsync(context, cut));
        try
        {
            await body.WriteUntilAsync(context, cut.Token);
        }
        finally
        {
            unrecorded?.Throw();
        }
    }

    private async Task ServeAsync(
        McpEventsStreamWire wire, McpEventsStreamFeed feed, McpStreamLease lease, McpEventBatch first)
    {
        var streams = services.GetRequiredService<McpEventStreams>();
        var stream = streams.Add();
        var loop = new McpEventsStreamLoop(feed, wire);
        try
        {
            var stopping = services.GetRequiredService<McpListenRegistry>().Stopping;
            await loop.RunAsync(first, stopping);
        }
        finally
        {
            unrecorded = loop.Unrecorded;
            lease.Dispose();
            streams.Remove(stream);
        }
    }
}
