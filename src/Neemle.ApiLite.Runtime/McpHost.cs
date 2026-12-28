using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

public abstract class McpHost
{
    // How a call that names no tool is answered: the JSON-RPC code and the text before the name. The legacy era answers
    // -32601 'Unknown MCP tool', the modern era -32602 'Unknown tool' (UC-041); the call routine is the same.
    internal readonly record struct UnknownTool(int Code, string Prefix)
    {
        internal string Answer(string id, string name) => McpWire.RpcError(id, Code, $"{Prefix}: {name}");
    }

    internal static readonly UnknownTool LegacyUnknownTool = new(-32601, "Unknown MCP tool");

    // The entity types of a refused tool call and of a refused use of an event type, as ApiLiteRefused is handed them.
    internal const string RefusedTool = "mcp.tool";
    internal const string RefusedEvent = "mcp.event";

    private static readonly IReadOnlyDictionary<string, string> NoSchemas = new Dictionary<string, string>(StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<string, McpGeneratedToolAccess> NoToolAccess =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, McpGeneratedToolAccess>(
            new Dictionary<string, McpGeneratedToolAccess>(StringComparer.Ordinal));

    private McpToolIndex? index;

    protected virtual IReadOnlyList<McpToolSpec> Catalogue => [];

    protected virtual IReadOnlyDictionary<string, string> OutputSchemas => NoSchemas;

    protected virtual IReadOnlyDictionary<string, McpGeneratedToolAccess> ToolAccess => NoToolAccess;

    // The event types the host declares, registered when the MCP path is mapped. The generated host overrides this from
    // the [McpEvent] types.
    protected virtual IReadOnlyList<McpEventType> EventTypes => [];

    protected virtual Task<string>? Dispatch(
        string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments) => null;

    // The overload the library calls: the same call, and the token that is cancelled when the request carrying it is
    // aborted. The default body is the six-parameter Dispatch, so a host that overrides only that one is called as it
    // always was. The generated override still targets the six-parameter one (the token reaches generated tools in
    // APIL-170).
    protected virtual Task<string>? Dispatch(
        string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments,
        CancellationToken cancellationToken) => Dispatch(name, services, caller, id, userId, arguments);

    // True for a tool that needs a caller who is a user: a call without one is refused 'Unauthorized' before the
    // arguments are read, so an anonymous caller learns nothing from an argument error. The generated host overrides
    // this from the tools' [Authorize] and [RequirePermission]; the tool's wrapper refuses an anonymous caller too.
    protected virtual bool RequiresAuthentication(string tool) => false;

    // A refusal the library decides itself, no check of the application having refused: the fact, for the application to
    // record. The actor is the caller's user id, Guid.Empty for a caller that has none. The library records and decides
    // nothing here. The generated host overrides this when the project declares [assembly: ApiLiteDenialAudit].
    protected virtual Task ApiLiteRefused(IServiceProvider services, Guid actor, string entityType, string attempted) =>
        Task.CompletedTask;

    internal Task HandRefusalAsync(McpToolInvocation call, string entityType) =>
        ApiLiteRefused(call.Services, McpVisibility.UserOf(call.Caller), entityType, call.Name);

    private Task HandToolRefusalAsync(McpToolInvocation call) => HandRefusalAsync(call, RefusedTool);

    internal IReadOnlyList<McpToolSpec> BaseTools => Catalogue;

    internal IReadOnlyDictionary<string, McpGeneratedToolAccess> AccessRows => ToolAccess;

    internal IReadOnlyList<McpEventType> DeclaredEventTypes => EventTypes;

    // The request is the one JSON-RPC object the host framing parsed: text that is not valid is -32700, and a document
    // that is not an object (an array, a scalar, null, the default element) is -32600, for every method and before
    // routing, so none of them reaches a tool or answers a result.
    public async Task<string> AnswerAsync(
        string? method, JsonElement request, string id, McpCaller caller, IServiceProvider services,
        ApiLiteOptions options) =>
        (await AnsweredAsync(new McpRequest(method, id, request), caller, services, options)).Body;

    internal async Task<McpAnswered> AnsweredAsync(
        McpRequest framed, McpCaller caller, IServiceProvider services, ApiLiteOptions options)
    {
        var (id, request) = (framed.Id, framed.Root);
        if (!JsonText.IsWellFormed(request)) return new(McpWire.RpcError(id, -32700, "Parse error"));
        if (request.ValueKind != JsonValueKind.Object) return new(McpWire.RpcError(id, -32600, "Invalid Request"));
        var listing = framed.Method == "tools/list" ? await ListAsync(caller, services, id) : null;
        var body = await McpJsonRpc.Route(
            framed.Method, id,
            () => McpJsonRpc.InitializeResult(options.McpServerName, options.Version, options.McpInstructions),
            () => listing!.Json,
            () => Call(request, id, caller, services, LegacyUnknownTool));
        return new(body, listing?.Scope ?? McpCacheScope.PerCaller);
    }

    private async Task<McpToolListing> ListAsync(McpCaller caller, IServiceProvider services, string id)
    {
        var (rows, view) = (ToolAccess, McpOverlayView.Of(services, Catalogue));
        var hidden = await McpVisibleTools.HiddenAsync(new McpVisibleRequest(view, rows, caller, services, id));
        return new(
            view.ListJson(OutputSchemas, hidden), McpCacheScope.Of(view, rows, McpVisibleTools.Hooked(services)));
    }

    // The one call routine of both eras: the era only chooses how an unknown tool is answered.
    internal async Task<string> Call(
        JsonElement request, string id, McpCaller caller, IServiceProvider services, UnknownTool unknown)
    {
        // The one reader of a tool call's params (the typed surface reads it too): an object with a string name.
        if (!new McpRequest(null, id, request).TryReadToolCall(out var call))
            return McpWire.RpcError(id, -32602, McpJsonRpc.ToolNameRequired);
        var (name, arguments) = call;
        var catalogue = Catalogue;
        var overlay = McpOverlayView.Of(services, catalogue);
        var declared = overlay.Index(services) ?? (index ??= new McpToolIndex(catalogue));
        if (!declared.Declared.ContainsKey(name)) return unknown.Answer(id, name);
        var runtime = overlay.Runtime(name);
        var invocation = new McpToolInvocation(name, services, caller, id, arguments.Json, RequestAborted(services));
        var visible = new McpVisibleRequest(overlay, ToolAccess, caller, services, id);
        if (await RefusalAsync(declared, visible, invocation, runtime) is { } refusal) return refusal;
        if (runtime is not null) return await McpRuntimeCall.Run(runtime, invocation, HandToolRefusalAsync);
        return await (Dispatch(
                name, services, caller, id, McpVisibility.UserOf(caller), arguments.Json, invocation.CancellationToken)
            ?? Task.FromResult(unknown.Answer(id, name)));
    }

    // The token of the request the call belongs to: its RequestAborted, as the HTTP context accessor holds it. A call
    // made outside a request (no services, no accessor, an accessor holding no context) has a token that is never
    // cancelled.
    internal static CancellationToken RequestAborted(IServiceProvider? services) =>
        services?.GetService<IHttpContextAccessor>()?.HttpContext?.RequestAborted ?? CancellationToken.None;

    private async Task<string?> RefusalAsync(
        McpToolIndex declared, McpVisibleRequest visible, McpToolInvocation call, McpRuntimeTool? runtime)
    {
        // A caller of a provider the tool does not allow is answered as a call with no credential is.
        if (runtime is null && !McpVisibleTools.SchemePermits(visible.Rows, call))
        {
            await HandToolRefusalAsync(call);
            return McpGateAdapter.Unauthorized(call.RpcId);
        }

        if (McpVisibility.UserOf(call.Caller) == Guid.Empty
            && (McpRegistryGate.NeedsUser(runtime) || RequiresAuthentication(call.Name)))
        {
            await HandToolRefusalAsync(call);
            return McpGateAdapter.NoUser(call);
        }

        var invalid = declared.ValidateShape(call.Name, call.Arguments)
            ?? declared.ValidateValues(call.Name, call.Arguments);
        if (await McpHiddenCall.RefusedAsync(visible, call, invalid is not null, HandToolRefusalAsync) is { } hidden)
            return hidden;
        return invalid is { } refused ? McpArgumentValidation.RefusedBeforeDispatch(call.RpcId, refused) : null;
    }
}
