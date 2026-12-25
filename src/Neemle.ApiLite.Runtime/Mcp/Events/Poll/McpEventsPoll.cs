using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpEventsPoll
{
    internal const string Method = "events/poll";

    internal static async Task<IResult> HandleAsync(McpModernCall call)
    {
        if (McpEventsPollRequest.HeaderRefusal(call) is { } header) return header;
        try
        {
            return await ServeAsync(call, McpEventsPollRequest.Parse(call.Root));
        }
        catch (McpEventRefusedException refused)
        {
            return McpEventsPollAnswer.Refused(call.Id, refused);
        }
    }

    private static Task<IResult> ServeAsync(McpModernCall call, McpEventsPollRequest request) =>
        McpEventsAccess.AdmittedAsync(call, request.Name, request.Arguments, async type =>
            type.Delivery.HasFlag(McpEventDelivery.Poll)
                ? await ReadAsync(call, type.Name, request)
                : McpEventsPollAnswer.NoDelivery(call.Id, "poll"));

    private static async Task<IResult> ReadAsync(McpModernCall call, string type, McpEventsPollRequest request)
    {
        var services = call.Http.RequestServices;
        try
        {
            var source = services.GetRequiredService<IMcpEventSource>();
            var batch = await source.ReadAsync(request.Read(type, call.Caller), call.Http.RequestAborted);
            var next = services.GetRequiredService<ApiLiteOptions>().Mcp.EventNextPollMs;
            return McpEventsPollAnswer.Batch(call.Id, type, batch, next);
        }
        catch (Exception error) when (error is not McpEventRefusedException)
        {
            call.Http.RequestAborted.ThrowIfCancellationRequested();
            return McpEventsPollAnswer.Failed(call.Id);
        }
    }
}
