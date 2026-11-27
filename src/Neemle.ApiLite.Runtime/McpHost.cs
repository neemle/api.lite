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
        McpCaller caller, Guid tenantId, Guid projectId, string entityType, Guid entityId, string action) => Task.CompletedTask;

    protected virtual Task<string?> AdmitAccount(
        IServiceProvider services, string rpcId, Guid userId, McpAccountScopeClass scope,
        string? tenantArg, string? projectArg, string? kind, string? idValue) =>
        Task.FromResult(scope == McpAccountScopeClass.AccountFree
            ? null
            : McpWire.ToolError(rpcId,
                $"this tool is declared [McpAccountScope({scope})] and {GetType().FullName} admits no account: "
                + "override AdmitAccount in the host class to decide which accounts a caller may reach"));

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
            return McpWire.RpcError(id, -32602, "Invalid params: 'name' is required");
        if (!Index.Declared.ContainsKey(name)) return McpWire.RpcError(id, -32601, $"Unknown MCP tool: {name}");
        var a = p.TryGetProperty("arguments", out var argumentsElement) ? argumentsElement : default;
        if ((Index.ValidateShape(name, a) ?? Index.ValidateValues(name, a)) is { } refused)
            return McpArgumentValidation.RefusedBeforeDispatch(id, refused);
        var userId = Guid.TryParse(caller.UserId, out var parsed) ? parsed : Guid.Empty;
        return await (Dispatch(name, services, caller, id, userId, a)
            ?? Task.FromResult(McpWire.RpcError(id, -32601, $"Unknown MCP tool: {name}")));
    }
}
