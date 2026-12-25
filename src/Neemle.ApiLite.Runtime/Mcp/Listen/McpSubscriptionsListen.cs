using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpSubscriptionsListen
{
    internal const string Method = "subscriptions/listen";

    private const string ToolsMember = "toolsListChanged";

    private const string EventsMember = "eventsListChanged";

    private const string NotABoolean = "Invalid params: eventsListChanged is not a boolean";

    internal static async Task<IResult> HandleAsync(McpModernCall call)
    {
        if (McpStreamRequestId.Refusal(call) is { } refused) return refused;
        if (Repeated(call.Root) is { } twice)
            return McpEventsPollAnswer.Refused(call.Id, McpEventRefusedException.Invalid(twice));
        if (!TryToolsListChanged(call.Root, out _))
            return McpRequestParams.Invalid(
                call.Id, "'params' and 'notifications' are objects and 'toolsListChanged' is a boolean");
        if (Unreadable(call.Root))
            return McpEraResult.Json(
                StatusCodes.Status400BadRequest,
                McpWire.RpcError(call.Id, McpEventsPollAnswer.InvalidParams, NotABoolean));
        var services = call.Http.RequestServices;
        var apiLite = services.GetRequiredService<ApiLiteOptions>();
        var options = apiLite.Mcp;
        var tools = Wants(call.Root, ToolsMember) && McpDiscoveryResult.HasRegistry(services);
        var events = Wants(call.Root, EventsMember) && McpEventsGate.Offered(services, apiLite);
        var outcome = await McpDiscoveryResult.SignalledAsync(services);
        var possible = !outcome.IsCompleted || await outcome;
        var subscription = new McpListenSubscription(
            call.Id, call.Caller, tools && possible, options.StreamQueueFrames, events && possible);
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

    private static string? Repeated(JsonElement root) =>
        McpJsonRpc.RepeatedParameter(root, "notifications")
        ?? McpJsonRpc.Twice(Filter(root).GetValueOrDefault(), ToolsMember, EventsMember);

    private static JsonElement? Filter(JsonElement root) => Member(Member(root, "params"), "notifications");

    // true opts in; false, null and an absent member do not; anything else is a wrong request, never dropped.
    private static bool Unreadable(JsonElement root) => Member(Filter(root), EventsMember) is
        { ValueKind: not (JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null) };

    private static bool Wants(JsonElement root, string member) =>
        Member(Filter(root), member) is { ValueKind: JsonValueKind.True };

    private static JsonElement? Member(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(name, out var child)
            ? child
            : null;
}
