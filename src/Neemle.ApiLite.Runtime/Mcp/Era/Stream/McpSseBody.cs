using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal sealed class McpSseBody(McpOptions options, Func<McpSseWriter, Task> produce) : IMcpStreamBody
{
    internal const string NotAcceptableText = "Accept must allow text/event-stream";

    internal static IResult Result(HttpContext context, Func<McpSseWriter, Task> produce) =>
        McpSseAccept.Allows(context.Request.Headers.Accept)
            ? McpEraResult.Stream(new McpSseBody(
                context.RequestServices.GetRequiredService<ApiLiteOptions>().Mcp, produce))
            : ApiHelpers.Error(StatusCodes.Status406NotAcceptable, NotAcceptableText);

    internal async Task WriteUntilAsync(HttpContext context, CancellationToken ended)
    {
        var aborted = context.RequestAborted;
        context.RequestAborted = ended;
        try
        {
            await WriteAsync(context);
        }
        finally
        {
            context.RequestAborted = aborted;
        }
    }

    public async Task WriteAsync(HttpContext context)
    {
        var aborted = context.RequestAborted;
        var writer = new McpSseWriter(context.Response, options, aborted);
        context.RequestAborted = writer.Closed;
        try
        {
            if (await writer.OpenAsync()) await produce(writer);
        }
        catch (OperationCanceledException) when (writer.Closed.IsCancellationRequested)
        {
        }
        finally
        {
            context.RequestAborted = aborted;
            await writer.CloseAsync();
        }
    }
}
