using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpSubscriptionsListen
{
    internal const string Method = "subscriptions/listen";

    internal static Task<IResult> HandleAsync(McpModernCall call)
    {
        if (!McpSseAccept.Allows(call.Http.Request.Headers.Accept))
            return Task.FromResult(
                ApiHelpers.Error(StatusCodes.Status406NotAcceptable, McpSseBody.NotAcceptableText));
        if (!McpStreamRequestId.Allows(call.Id))
            return Task.FromResult(McpEraResult.Json(
                StatusCodes.Status400BadRequest, McpWire.RpcError("null", -32600, "Invalid Request")));
        var services = call.Http.RequestServices;
        var options = services.GetRequiredService<ApiLiteOptions>().Mcp;
        var listChanged = McpDiscoveryResult.SendsListChanged(services) && WantsToolsListChanged(call.Root);
        var subscription = new McpListenSubscription(
            call.Id, call.Caller, listChanged, options.StreamQueueFrames);
        return Task.FromResult(McpEraResult.Stream(new McpListenBody(
            options, services.GetRequiredService<McpStreamBudget>(),
            services.GetRequiredService<McpListenRegistry>(), subscription)));
    }

    private static bool WantsToolsListChanged(JsonElement root) =>
        Member(Member(root, "params"), "notifications") is { } filter
        && Member(filter, "toolsListChanged") is { ValueKind: JsonValueKind.True };

    private static JsonElement? Member(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(name, out var child)
            ? child
            : null;
}
