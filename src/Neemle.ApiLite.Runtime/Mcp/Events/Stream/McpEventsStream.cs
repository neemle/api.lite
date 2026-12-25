using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal static class McpEventsStream
{
    internal const string Method = "events/stream";

    internal static async Task<IResult> HandleAsync(McpModernCall call)
    {
        if ((McpStreamRequestId.Refusal(call) ?? McpEventsPollRequest.HeaderRefusal(call)) is { } refused)
            return refused;
        try
        {
            return await ServeAsync(call, McpEventsStreamRequest.Parse(call.Root));
        }
        catch (McpEventRefusedException error)
        {
            return McpEventsPollAnswer.Refused(call.Id, error);
        }
    }

    private static Task<IResult> ServeAsync(McpModernCall call, McpEventsStreamRequest request) =>
        McpEventsAccess.AdmittedAsync(call, request.Read.Name, request.Read.Arguments, type => Task.FromResult(
            type.Delivery.HasFlag(McpEventDelivery.Push)
                ? McpEraResult.Stream(new McpEventsStreamBody(new McpEventsSubscription(
                    call.Id, call.Caller, call.Http.RequestServices, type, request)))
                : McpEventsPollAnswer.NoDelivery(call.Id, "push")));
}
