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
            return McpEventsPollAnswer.Error(call.Id, McpEventsPollAnswer.InvalidParams, refused.Message);
        }
    }

    private static async Task<IResult> ServeAsync(McpModernCall call, McpEventsPollRequest request)
    {
        var services = call.Http.RequestServices;
        var types = services.GetRequiredService<IMcpEventTypeRegistry>().Snapshot().Types;
        if (!types.TryGetValue(request.Name, out var type))
            return McpEventsPollAnswer.Error(call.Id, McpEventsPollAnswer.NotFound, "NotFound");
        var invocation = new McpToolInvocation(
            type.Name, services, call.Caller, call.Id, request.Arguments, call.Http.RequestAborted);
        if (await McpRegistryGate.RefusedAsync(type.Security!, invocation) is { } refused)
            return refused.Length == 0
                ? Results.Empty
                : McpEventsPollAnswer.Error(call.Id, McpEventsPollAnswer.Forbidden, "Forbidden");
        return type.Delivery.HasFlag(McpEventDelivery.Poll)
            ? await ReadAsync(call, type.Name, request)
            : McpEventsPollAnswer.NoDelivery(call.Id, "poll");
    }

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
            return McpEventsPollAnswer.Error(call.Id, McpEventsPollAnswer.InternalError, "Internal error");
        }
    }
}
