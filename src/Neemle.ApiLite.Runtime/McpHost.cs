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

    private McpToolIndex Index => index ??= new McpToolIndex(Catalogue);

    public Task<string> AnswerAsync(
        string? method, JsonElement request, string id, McpCaller caller, IServiceProvider services, ApiLiteOptions options) =>
        McpJsonRpc.Route(
            method, id,
            () => McpJsonRpc.InitializeResult(options.McpServerName, options.Version, options.McpInstructions),
            () => McpToolsListJson.Render(Catalogue, OutputSchemas),
            () => Call(request, id, caller, services));

    private async Task<string> Call(JsonElement request, string id, McpCaller caller, IServiceProvider services)
    {
        if (!request.TryGetProperty("params", out var p) || p.ValueKind != JsonValueKind.Object
            || !p.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String
            || nameElement.GetString() is not { } name)
            return McpWire.RpcError(id, -32602, McpJsonRpc.ToolNameRequired);
        if (!Index.Declared.ContainsKey(name)) return McpWire.RpcError(id, -32601, $"Unknown MCP tool: {name}");
        var a = p.TryGetProperty("arguments", out var argumentsElement) ? argumentsElement : default;
        var userId = Guid.TryParse(caller.UserId, out var parsed) ? parsed : Guid.Empty;
        if (Refusal(name, a, userId, id) is { } refusal) return refusal;
        return await (Dispatch(name, services, caller, id, userId, a)
            ?? Task.FromResult(McpWire.RpcError(id, -32601, $"Unknown MCP tool: {name}")));
    }

    // What a call is refused with before it is dispatched, or null: no user for a tool that needs one, then the shape
    // and the values of the arguments.
    private string? Refusal(string name, JsonElement arguments, Guid userId, string id)
    {
        if (userId == Guid.Empty && RequiresAuthentication(name))
            return AdmissionRefusal.Refused(id, ApiHelpers.UnauthorizedText);
        return (Index.ValidateShape(name, arguments) ?? Index.ValidateValues(name, arguments)) is { } refused
            ? McpArgumentValidation.RefusedBeforeDispatch(id, refused)
            : null;
    }
}
