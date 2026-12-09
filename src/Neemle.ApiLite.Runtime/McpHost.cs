using System.Text.Json;

namespace Neemle.ApiLite;

public abstract class McpHost
{
    private static readonly IReadOnlyDictionary<string, string> NoSchemas = new Dictionary<string, string>(StringComparer.Ordinal);

    private McpToolIndex? index;

    protected virtual IReadOnlyList<McpToolSpec> Catalogue => [];

    protected virtual IReadOnlyDictionary<string, string> OutputSchemas => NoSchemas;

    protected virtual Task<string>? Dispatch(
        string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments) => null;

    protected virtual Task Audit(
        McpCaller caller, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) => Task.CompletedTask;

    protected virtual Task<string?> AdmitTenancy(
        IServiceProvider services, string rpcId, Guid userId, McpTenancyClass scope,
        string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
        Task.FromResult(scope == McpTenancyClass.TenantFree
            ? null
            : McpWire.ToolError(rpcId,
                $"this tool is declared [McpTenancy({scope})] and {GetType().FullName} admits no tenancy: "
                + "override AdmitTenancy in the host class to decide which tenants and scopes a caller may reach"));

    // True for a tool that needs a caller who is a user: a call without one is refused 'Unauthorized' before the
    // arguments are read, so an anonymous caller learns nothing from an argument error. The generated host overrides
    // this from the tools' [Authorize] and [RequirePermission]; the tool's wrapper refuses an anonymous caller too.
    protected virtual bool RequiresAuthentication(string tool) => false;

    internal IReadOnlyList<McpToolSpec> BaseTools => Catalogue;

    // The request is the one JSON-RPC object the host framing parsed: text that is not valid is -32700, and a document
    // that is not an object (an array, a scalar, null, the default element) is -32600, for every method and before
    // routing, so none of them reaches a tool or answers a result.
    public Task<string> AnswerAsync(
        string? method, JsonElement request, string id, McpCaller caller, IServiceProvider services,
        ApiLiteOptions options)
    {
        if (!JsonText.IsWellFormed(request)) return Task.FromResult(McpWire.RpcError(id, -32700, "Parse error"));
        if (request.ValueKind != JsonValueKind.Object)
            return Task.FromResult(McpWire.RpcError(id, -32600, "Invalid Request"));
        return McpJsonRpc.Route(
            method, id,
            () => McpJsonRpc.InitializeResult(options.McpServerName, options.Version, options.McpInstructions),
            () => McpOverlayView.Of(services, Catalogue).ListJson(OutputSchemas),
            () => Call(request, id, caller, services));
    }

    private async Task<string> Call(JsonElement request, string id, McpCaller caller, IServiceProvider services)
    {
        // The one reader of a tool call's params (the typed surface reads it too): an object with a string name.
        if (!new McpRequest(null, id, request).TryReadToolCall(out var call))
            return McpWire.RpcError(id, -32602, McpJsonRpc.ToolNameRequired);
        var (name, arguments) = call;
        var catalogue = Catalogue;
        var overlay = McpOverlayView.Of(services, catalogue);
        var declared = overlay.Index(services) ?? (index ??= new McpToolIndex(catalogue));
        if (!declared.Declared.ContainsKey(name)) return McpWire.RpcError(id, -32601, $"Unknown MCP tool: {name}");
        var runtime = overlay.Runtime(name);
        if (runtime is not null && !McpOverlayView.Open(runtime))
            return AdmissionRefusal.Refused(id, ApiHelpers.ForbiddenText);
        var userId = Guid.TryParse(caller.UserId, out var parsed) ? parsed : Guid.Empty;
        if (Refusal(declared, name, arguments.Json, userId, id) is { } refusal) return refusal;
        if (runtime is not null)
            return await McpRuntimeCall.Run(runtime, new McpToolInvocation(name, services, caller, id, arguments.Json));
        return await (Dispatch(name, services, caller, id, userId, arguments.Json)
            ?? Task.FromResult(McpWire.RpcError(id, -32601, $"Unknown MCP tool: {name}")));
    }

    // What a call is refused with before it is dispatched, or null: no user for a tool that needs one, then the shape
    // and the values of the arguments.
    private string? Refusal(McpToolIndex declared, string name, JsonElement arguments, Guid userId, string id)
    {
        if (userId == Guid.Empty && RequiresAuthentication(name))
            return AdmissionRefusal.Refused(id, ApiHelpers.UnauthorizedText);
        return (declared.ValidateShape(name, arguments) ?? declared.ValidateValues(name, arguments)) is { } refused
            ? McpArgumentValidation.RefusedBeforeDispatch(id, refused)
            : null;
    }
}
