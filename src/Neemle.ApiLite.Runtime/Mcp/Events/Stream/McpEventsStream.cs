using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpEventsStream
{
    internal const string Method = "events/stream";

    internal static async Task<IResult> HandleAsync(McpModernCall call)
    {
        if (HttpRefusal(call) is { } refused) return refused;
        try
        {
            return await ServeAsync(call, McpEventsStreamRequest.Parse(call.Root));
        }
        catch (McpEventRefusedException error)
        {
            return McpEventsPollAnswer.Error(call.Id, McpEventsPollAnswer.InvalidParams, error.Message);
        }
    }

    private static IResult? HttpRefusal(McpModernCall call)
    {
        if (!McpSseAccept.Allows(call.Http.Request.Headers.Accept))
            return ApiHelpers.Error(StatusCodes.Status406NotAcceptable, McpSseBody.NotAcceptableText);
        if (!McpStreamRequestId.Allows(call.Id))
            return McpEraResult.Json(
                StatusCodes.Status400BadRequest, McpWire.RpcError("null", -32600, "Invalid Request"));
        return McpEventsPollRequest.HeaderRefusal(call);
    }

    private static async Task<IResult> ServeAsync(McpModernCall call, McpEventsStreamRequest request)
    {
        var services = call.Http.RequestServices;
        var types = services.GetRequiredService<IMcpEventTypeRegistry>().Snapshot().Types;
        if (!types.TryGetValue(request.Name, out var type))
            return McpEventsPollAnswer.Error(call.Id, McpEventsPollAnswer.NotFound, "NotFound");
        var subscription = new McpEventsSubscription(call.Id, call.Caller, services, type, request);
        if (await subscription.RefusedAsync(type.Security!, call.Http.RequestAborted) is { } refused)
            return refused.Length == 0
                ? Results.Empty
                : McpEventsPollAnswer.Error(call.Id, McpEventsPollAnswer.Forbidden, "Forbidden");
        return type.Delivery.HasFlag(McpEventDelivery.Push)
            ? McpEraResult.Stream(new McpEventsStreamBody(subscription))
            : McpEventsPollAnswer.NoDelivery(call.Id, "push");
    }
}
