using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal sealed class McpEventsStreamBody(McpEventsSubscription subscription) : IMcpStreamBody
{
    internal const int ExhaustedCode = -32025;

    internal const string ExhaustedText = "ResourceExhausted";

    private readonly IServiceProvider services = subscription.Services;

    private readonly McpOptions options = subscription.Services.GetRequiredService<ApiLiteOptions>().Mcp;

    public async Task WriteAsync(HttpContext context)
    {
        var budget = services.GetRequiredService<McpStreamBudget>();
        using var lease = budget.TryAcquire(subscription.Caller.UserId ?? "");
        if (lease is null)
        {
            await FullAsync(context);
            return;
        }

        var feed = new McpEventsStreamFeed(services.GetRequiredService<IMcpEventSource>(), subscription);
        McpEventBatch first;
        try
        {
            first = await feed.ReadAsync(context.RequestAborted);
        }
        catch (Exception error)
        {
            context.RequestAborted.ThrowIfCancellationRequested();
            await Failure(error).ExecuteAsync(context);
            return;
        }

        await StreamAsync(context, writer => ServeAsync(writer, feed, lease, first));
    }

    private IResult Failure(Exception error) => error is McpEventRefusedException
        ? McpEventsPollAnswer.Error(subscription.Id, McpEventsPollAnswer.InvalidParams, error.Message)
        : McpEventsPollAnswer.Error(subscription.Id, McpEventsPollAnswer.InternalError, "Internal error");

    private Task FullAsync(HttpContext context)
    {
        context.Response.Headers.RetryAfter = McpListenBody.RetryAfterSeconds;
        return McpEventsPollAnswer.DataError(
            subscription.Id, StatusCodes.Status503ServiceUnavailable, ExhaustedCode, ExhaustedText, writer =>
            {
                writer.WriteString("limit", "streams");
                writer.WriteNumber("max", options.MaxStreams);
            }).ExecuteAsync(context);
    }

    private async Task StreamAsync(HttpContext context, Func<McpEventsStreamWire, Task> serve)
    {
        var aborted = context.RequestAborted;
        using var cut = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        context.RequestAborted = cut.Token;
        try
        {
            await new McpSseBody(options, writer => serve(new McpEventsStreamWire(writer, context, cut, options)))
                .WriteAsync(context);
        }
        finally
        {
            context.RequestAborted = aborted;
        }
    }

    private async Task ServeAsync(
        McpEventsStreamWire wire, McpEventsStreamFeed feed, McpStreamLease lease, McpEventBatch first)
    {
        var streams = services.GetRequiredService<McpEventStreams>();
        var stream = streams.Add();
        try
        {
            var stopping = services.GetRequiredService<McpListenRegistry>().Stopping;
            await new McpEventsStreamLoop(feed, wire).RunAsync(first, stopping);
        }
        finally
        {
            lease.Dispose();
            streams.Remove(stream);
        }
    }
}
