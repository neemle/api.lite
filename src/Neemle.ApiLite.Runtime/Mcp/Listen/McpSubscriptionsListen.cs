using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpSubscriptionsListen
{
    internal const string Method = "subscriptions/listen";

    internal static async Task<IResult> HandleAsync(McpModernCall call)
    {
        if (!McpSseAccept.Allows(call.Http.Request.Headers.Accept))
            return ApiHelpers.Error(StatusCodes.Status406NotAcceptable, McpSseBody.NotAcceptableText);
        if (!McpStreamRequestId.Allows(call.Id))
            return McpEraResult.Json(
                StatusCodes.Status400BadRequest, McpWire.RpcError("null", -32600, "Invalid Request"));
        var services = call.Http.RequestServices;
        var options = services.GetRequiredService<ApiLiteOptions>().Mcp;
        var wanted = WantsToolsListChanged(call.Root);
        var outcome = await McpDiscoveryResult.ListChangedAsync(services);
        var possible = !outcome.IsCompleted || await outcome;
        var subscription = new McpListenSubscription(
            call.Id, call.Caller, wanted && possible, options.StreamQueueFrames);
        return McpEraResult.Stream(new McpListenBody(
            options, services.GetRequiredService<McpStreamBudget>(),
            services.GetRequiredService<McpListenRegistry>(), subscription, outcome));
    }

    private static bool WantsToolsListChanged(JsonElement root) =>
        Member(Member(root, "params"), "notifications") is { } filter
        && Member(filter, "toolsListChanged") is { ValueKind: JsonValueKind.True };

    private static JsonElement? Member(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(name, out var child)
            ? child
            : null;
}
