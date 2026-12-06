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

    private McpToolIndex Index => index ??= new McpToolIndex(Catalogue);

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
            () => McpToolsListJson.Render(Catalogue, OutputSchemas),
            () => Call(request, id, caller, services));
    }

    private async Task<string> Call(JsonElement request, string id, McpCaller caller, IServiceProvider services)
    {
        if (!request.TryGetProperty("params", out var p) || p.ValueKind != JsonValueKind.Object
            || !p.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String
            || nameElement.GetString() is not { } name)
            return McpWire.RpcError(id, -32602, McpJsonRpc.ToolNameRequired);
        if (!Index.Declared.ContainsKey(name)) return McpWire.RpcError(id, -32601, $"Unknown MCP tool: {name}");
        var a = p.TryGetProperty("arguments", out var argumentsElement) ? argumentsElement : default;
        if ((Index.ValidateShape(name, a) ?? Index.ValidateValues(name, a)) is { } refused)
            return McpArgumentValidation.RefusedBeforeDispatch(id, refused);
        var userId = Guid.TryParse(caller.UserId, out var parsed) ? parsed : Guid.Empty;
        return await (Dispatch(name, services, caller, id, userId, a)
            ?? Task.FromResult(McpWire.RpcError(id, -32601, $"Unknown MCP tool: {name}")));
    }
}
