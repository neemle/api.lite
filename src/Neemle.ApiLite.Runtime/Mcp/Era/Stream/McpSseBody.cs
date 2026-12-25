using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal sealed class McpSseBody(McpOptions options, Func<McpSseWriter, Task> produce, Func<Task>? stalled = null)
    : IMcpStreamBody
{
    internal const string NotAcceptableText = "Accept must allow text/event-stream";

    internal static IResult Result(HttpContext context, Func<McpSseWriter, Task> produce) =>
        McpSseAccept.Allows(context.Request.Headers.Accept)
            ? McpEraResult.Stream(new McpSseBody(
                context.RequestServices.GetRequiredService<ApiLiteOptions>().Mcp, produce))
            : ApiHelpers.Error(StatusCodes.Status406NotAcceptable, NotAcceptableText);

    internal Task WriteUntilAsync(HttpContext context, CancellationToken ended) =>
        SwappedAsync(context, ended, () => WriteAsync(context));

    public async Task WriteAsync(HttpContext context)
    {
        var writer = new McpSseWriter(context.Response, options, context.RequestAborted, stalled);
        try
        {
            await SwappedAsync(context, writer.Closed, () => ProduceAsync(writer));
        }
        finally
        {
            await writer.CloseAsync();
        }
    }

    private static async Task SwappedAsync(HttpContext context, CancellationToken token, Func<Task> run)
    {
        var aborted = context.RequestAborted;
        context.RequestAborted = token;
        try
        {
            await run();
        }
        finally
        {
            context.RequestAborted = aborted;
        }
    }

    private async Task ProduceAsync(McpSseWriter writer)
    {
        try
        {
            if (await OpenAsync(writer)) await produce(writer);
        }
        catch (OperationCanceledException) when (writer.Closed.IsCancellationRequested)
        {
        }
    }

    private Task<bool> OpenAsync(McpSseWriter writer) => stalled is null
        ? writer.OpenAsync()
        : McpBoundedWrite.RunAsync(writer.OpenAsync, options.ProgressWriteTimeout, options.TimeProvider, stalled);
}
