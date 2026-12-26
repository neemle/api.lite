using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpSubscriptionsListen
{
    internal const string Method = "subscriptions/listen";

    private const string ToolsMember = "toolsListChanged";

    private const string EventsMember = "eventsListChanged";

    private const string NotAnObject = "Invalid params: notifications is not an object";

    private const string ParamsNotAnObject = "Invalid params: params";

    internal static async Task<IResult> HandleAsync(McpModernCall call)
    {
        if (McpStreamRequestId.Refusal(call) is { } refused) return refused;
        if (Repeated(call.Root) is { } twice)
            return McpEventsPollAnswer.Refused(call.Id, McpEventRefusedException.Invalid(twice));
        if (Flaw(call.Root) is { } flaw)
            return McpEraResult.Json(
                StatusCodes.Status400BadRequest,
                McpWire.RpcError(call.Id, McpEventsPollAnswer.InvalidParams, flaw));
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

    private static string? Repeated(JsonElement root) =>
        McpJsonRpc.RepeatedParameter(root, "notifications")
        ?? McpJsonRpc.Twice(Filter(root).GetValueOrDefault(), ToolsMember, EventsMember);

    private static JsonElement? Filter(JsonElement root) => Member(Member(root, "params"), "notifications");

    // Absent or null params, or an absent or null filter, ask for nothing. Params or a filter that is not an object,
    // or an opt-in that is not a boolean, is a wrong request, never dropped.
    private static string? Flaw(JsonElement root)
    {
        if (Member(root, "params") is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null) })
            return ParamsNotAnObject;
        if (Filter(root) is not { ValueKind: not JsonValueKind.Null } filter) return null;
        if (filter.ValueKind != JsonValueKind.Object) return NotAnObject;
        return NotABoolean(filter, ToolsMember) ?? NotABoolean(filter, EventsMember);
    }

    // true opts in; false, null and an absent member do not.
    private static string? NotABoolean(JsonElement filter, string member) => Member(filter, member) is
        { ValueKind: not (JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null) }
            ? "Invalid params: " + member + " is not a boolean"
            : null;

    private static bool Wants(JsonElement root, string member) =>
        Member(Filter(root), member) is { ValueKind: JsonValueKind.True };

    private static JsonElement? Member(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(name, out var child)
            ? child
            : null;
}
