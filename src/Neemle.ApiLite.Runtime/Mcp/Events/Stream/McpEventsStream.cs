using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal static class McpEventsStream
{
    internal const string Method = "events/stream";

    internal static Task<IResult> HandleAsync(McpModernCall call) =>
        McpStreamRequestId.Refusal(call) is { } refused
            ? Task.FromResult(refused)
            : McpEventsAccess.RefusingAsync(call, () => ServeAsync(call, McpEventsStreamRequest.Parse(call.Root)));

    private static Task<IResult> ServeAsync(McpModernCall call, McpEventsStreamRequest request) =>
        McpEventsAccess.AdmittedAsync(call, request.Read.Name, request.Read.Arguments, type => Task.FromResult(
            type.Delivery.HasFlag(McpEventDelivery.Push)
                ? McpEraResult.Stream(new McpEventsStreamBody(new McpEventsSubscription(
                    call.Id, call.Caller, call.Http.RequestServices, type, request)))
                : McpEventsPollAnswer.NoDelivery(call.Id, "push")));
}
