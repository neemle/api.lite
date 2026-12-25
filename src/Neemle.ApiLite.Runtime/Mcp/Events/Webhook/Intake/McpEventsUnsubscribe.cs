using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// events/unsubscribe. The principal is part of the key, so another principal's subscription is simply not found. No
// access question is asked of the event type: an owner can leave a type that is gone or no longer open to them.
internal static class McpEventsUnsubscribe
{
    internal const string Method = "events/unsubscribe";

    internal static Task<IResult> HandleAsync(McpModernCall call) =>
        McpWebhookAnswers.RefusingAsync(call, () => ServeAsync(call));

    private static Task<IResult> ServeAsync(McpModernCall call)
    {
        McpWebhookParams.RefuseRepeated(call.Root, "delivery");
        var read = McpEventsPollRequest.Parse(call.Root, paged: false);
        var delivery = McpWebhookParams.Delivery(call.Root.GetProperty("params"));
        var url = McpWebhookParams.Text(delivery, "url");
        if (call.Caller.UserId is not { } principal) return McpWebhookAnswers.Unauthenticated(call.Id);
        var services = call.Http.RequestServices;
        var options = services.GetRequiredService<ApiLiteOptions>().Mcp;
        var arguments = McpEventArguments.Key(
            read.Arguments, options.EventArgumentsMaxBytes, options.EventArgumentsMaxDepth);
        var name = McpEventsAccess.Find(services, read.Name) is { } type ? type.Name : read.Name;
        var id = McpWebhookKey.Id(principal, url, name, arguments);
        return McpEventsAccess.ReadingAsync(call, () => RemoveAsync(call, id, options.TimeProvider));
    }

    private static async Task<IResult> RemoveAsync(McpModernCall call, string id, TimeProvider time)
    {
        var store = call.Http.RequestServices.GetRequiredService<IMcpWebhookStore>();
        var abort = call.Http.RequestAborted;
        var held = await store.FindAsync(id, abort);
        if (held is null || held.Expired(time.GetUtcNow())) return McpWebhookAnswers.NoSubscription(call.Id);
        await store.RemoveAsync(id, abort);
        await call.Http.RequestServices.GetRequiredService<McpWebhookDelivery>().CancelAsync(id);
        return McpWebhookAnswers.Unsubscribed(call.Id);
    }
}
