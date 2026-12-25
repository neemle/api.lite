using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal sealed class McpEventsStreamBody(McpEventsSubscription subscription) : IMcpStreamBody
{
    internal const int ExhaustedCode = -32025;

    internal const string ExhaustedText = "ResourceExhausted";

    private readonly IServiceProvider services = subscription.Services;

    private readonly McpOptions options = subscription.Services.GetRequiredService<ApiLiteOptions>().Mcp;

    public Task WriteAsync(HttpContext context) => McpStreamSlot.LeasedAsync(
        context, services.GetRequiredService<McpStreamBudget>(), subscription.Caller, Full,
        lease => OpenAsync(context, lease));

    private async Task OpenAsync(HttpContext context, McpStreamLease lease)
    {
        McpEventsStreamFeed feed;
        McpEventsStreamBatch first;
        try
        {
            feed = new McpEventsStreamFeed(services.GetRequiredService<IMcpEventSource>(), subscription);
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

    private IResult Failure(Exception error) => error is McpEventRefusedException refused
        ? McpEventsPollAnswer.Refused(subscription.Id, refused)
        : McpEventsPollAnswer.Failed(subscription.Id);

    private IResult Full() => McpEventsPollAnswer.DataError(
        subscription.Id, StatusCodes.Status503ServiceUnavailable, ExhaustedCode, ExhaustedText, writer =>
        {
            writer.WriteString("limit", "streams");
            writer.WriteNumber("max", options.MaxStreams);
        });

    private async Task StreamAsync(HttpContext context, Func<McpEventsStreamWire, Task> serve)
    {
        using var cut = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        await new McpSseBody(options, writer => serve(new McpEventsStreamWire(writer, context, cut, options)))
            .WriteUntilAsync(context, cut.Token);
    }

    private async Task ServeAsync(
        McpEventsStreamWire wire, McpEventsStreamFeed feed, McpStreamLease lease, McpEventsStreamBatch first)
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
