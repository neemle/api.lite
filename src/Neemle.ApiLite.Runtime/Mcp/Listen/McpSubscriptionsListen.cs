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
        if (!TryToolsListChanged(call.Root, out var wanted))
            return McpRequestParams.Invalid(
                call.Id, "'params' and 'notifications' are objects and 'toolsListChanged' is a boolean");
        var services = call.Http.RequestServices;
        var options = services.GetRequiredService<ApiLiteOptions>().Mcp;
        var outcome = await McpDiscoveryResult.ListChangedAsync(services);
        var possible = !outcome.IsCompleted || await outcome;
        var subscription = new McpListenSubscription(
            call.Id, call.Caller, wanted && possible, options.StreamQueueFrames);
        return McpEraResult.Stream(new McpListenBody(
            options, services.GetRequiredService<McpStreamBudget>(),
            services.GetRequiredService<McpListenRegistry>(), subscription, outcome));
    }

    private static bool TryToolsListChanged(JsonElement root, out bool wanted)
    {
        wanted = false;
        if (!McpRequestParams.Allows(root, "params", out var parameters, JsonValueKind.Object)
            || !McpRequestParams.Allows(parameters, "notifications", out var filter, JsonValueKind.Object)
            || !McpRequestParams.Allows(
                filter, "toolsListChanged", out var changed, JsonValueKind.True, JsonValueKind.False))
            return false;
        wanted = changed.ValueKind == JsonValueKind.True;
        return true;
    }
}
