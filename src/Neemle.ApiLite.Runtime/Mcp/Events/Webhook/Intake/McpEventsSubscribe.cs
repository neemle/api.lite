using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// events/subscribe: a new subscription, and the refresh of one, which is the same call with the same key.
internal static class McpEventsSubscribe
{
    internal const string Method = "events/subscribe";

    internal static Task<IResult> HandleAsync(McpModernCall call) => McpWebhookAnswers.RefusingAsync(
        call, () => ServeAsync(call, McpWebhookSubscribeRequest.Parse(call.Root)));

    private static Task<IResult> ServeAsync(McpModernCall call, McpWebhookSubscribeRequest request)
    {
        if (McpWebhookKey.Principal(call.Caller) is not { } principal)
            return McpWebhookAnswers.UnauthenticatedAsync(call, request.Read.Name, request.Read.Arguments);
        return McpEventsAccess.AdmittedAsync(call, request.Read.Name, request.Read.Arguments, async type =>
            type.Delivery.HasFlag(McpEventDelivery.Webhook)
                ? await AcceptAsync(call, type, principal, request)
                : McpEventsPollAnswer.NoDelivery(call.Id, "webhook"));
    }

    private static Task<IResult> AcceptAsync(
        McpModernCall call, McpEventType type, string principal, McpWebhookSubscribeRequest request)
    {
        var url = McpWebhookParams.Callback(request.Url);
        var signer = McpWebhookParams.Signer(request.Secret);
        var options = call.Http.RequestServices.GetRequiredService<ApiLiteOptions>().Mcp;
        var arguments = McpEventArguments.Key(
            request.Read.Arguments, options.EventArgumentsMaxBytes, options.EventArgumentsMaxDepth);
        var id = McpWebhookKey.Id(principal, request.Url, type.Name, arguments);
        // The position is set once the source has read it, and the expiry once it is granted.
        var asked = new McpWebhookSubscription(id, call.Caller, type.Name, arguments, url, request.Secret, "")
        {
            InputSchema = type.InputSchema,
            PayloadSchema = type.PayloadSchema,
            MaxAgeMs = request.Read.MaxAgeMs,
            MaxAgeAskedAt = options.TimeProvider.GetUtcNow(),
            Revision = McpWebhookIds.NewWebhookId(McpRandomSource.Default),
        };
        return McpEventsAccess.ReadingAsync(call, () => StoreAsync(call, request, signer, asked, options));
    }

    // The source is read first, so that nothing published while the endpoint is verified is passed over. A key that is
    // not held is stored only after its endpoint echoed the challenge.
    private static async Task<IResult> StoreAsync(
        McpModernCall call, McpWebhookSubscribeRequest request, McpWebhookSigner signer, McpWebhookSubscription asked,
        McpOptions options)
    {
        var services = call.Http.RequestServices;
        var abort = call.Http.RequestAborted;
        var batch = await services.GetRequiredService<IMcpEventSource>()
            .ReadAsync(request.Read.Read(asked.Name, call.Caller), abort);
        var store = services.GetRequiredService<IMcpWebhookStore>();
        var held = await store.FindAsync(asked.Id, abort);
        if (held is null || held.Expired(options.TimeProvider.GetUtcNow()))
        {
            var reason = await McpWebhookHandshake.VerifyAsync(
                services.GetRequiredService<IMcpWebhookClient>(), signer, McpRandomSource.Default,
                options.TimeProvider, asked.Url, asked.Id, abort);
            if (reason is not null) return McpWebhookAnswers.Unverified(call.Id, reason);
        }

        var subscription = asked with
        {
            // Never past an occurrence that is not delivered yet.
            Cursor = batch.Events.Count == 0 ? batch.Cursor : request.Read.Cursor ?? batch.Cursor,
            RefreshBefore = Expiry(request, options, store.IsDurable),
        };
        await store.SaveAsync(subscription, abort);
        return McpWebhookAnswers.Subscribed(call.Id, subscription, batch.Truncated);
    }

    private static DateTimeOffset? Expiry(McpWebhookSubscribeRequest request, McpOptions options, bool durable)
    {
        var now = options.TimeProvider.GetUtcNow();
        if (request.NoExpiry) return durable ? null : now.AddMilliseconds(options.WebhookTtlMaxMs);
        var asked = request.TtlMs ?? options.WebhookTtlMs;
        return now.AddMilliseconds(Math.Min(Math.Max(asked, options.WebhookTtlMinMs), options.WebhookTtlMaxMs));
    }
}
