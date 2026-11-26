using System.Text;
using System.Text.Json;

namespace Neemle.ApiLite;

public abstract class McpHost
{
    private static readonly IReadOnlyDictionary<string, string> NoSchemas = new Dictionary<string, string>(StringComparer.Ordinal);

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

    public async Task<string?> AnswerAsync(JsonElement request, McpCaller caller, IServiceProvider services, ApiLiteOptions options)
    {
        if (request.ValueKind != JsonValueKind.Object || !request.TryGetProperty("id", out var idElement)) return null;
        var id = idElement.GetRawText();
        var method = request.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
        return method switch
        {
            "initialize" => McpWire.Envelope(id, Initialize(options)),
            "ping" => McpWire.Envelope(id, "{}"),
            "tools/list" => McpWire.Envelope(id, ToolsList()),
            "tools/call" => await Call(request, id, caller, services),
            _ => McpWire.RpcError(id, -32601, $"Method not found: {method}"),
        };
    }

    private async Task<string> Call(JsonElement request, string id, McpCaller caller, IServiceProvider services)
    {
        if (!request.TryGetProperty("params", out var p) || p.ValueKind != JsonValueKind.Object
            || !p.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String
            || nameElement.GetString() is not { } name)
            return McpWire.RpcError(id, -32602, "Invalid params: 'name' is required");
        var tool = Catalogue.FirstOrDefault(t => t.Name == name);
        if (tool.Name is null) return McpWire.RpcError(id, -32601, $"Unknown MCP tool: {name}");
        var a = p.TryGetProperty("arguments", out var argumentsElement) ? argumentsElement : default;
        var required = tool.Args.Where(x => x.Required)
            .Select(x => new McpArgumentValidation.McpRequiredArgument(x.Name, x.SatisfiedBy)).ToList();
        var refused = McpArgumentValidation.Validate(name, [.. tool.Args.Select(x => x.Name)], McpArgs.ArgumentNames(a))
            ?? McpArgumentValidation.ValidateNoDuplicates(name, McpArgs.ArgumentNames(a))
            ?? McpArgumentValidation.ValidateRequired(name, required, McpArgs.ArgumentKinds(a))
            ?? McpArgumentValidation.ValidateKinds(name, McpArgumentValidation.Contracts(tool), McpArgs.ArgumentKinds(a));
        if (refused is not null) return McpArgumentValidation.RefusedBeforeDispatch(id, refused);
        var userId = Guid.TryParse(caller.UserId, out var parsed) ? parsed : Guid.Empty;
        return await (Dispatch(name, services, caller, id, userId, a)
            ?? Task.FromResult(McpWire.RpcError(id, -32601, $"Unknown MCP tool: {name}")));
    }

    private static string Initialize(ApiLiteOptions options) => Write(w =>
    {
        w.WriteStartObject();
        w.WriteString("protocolVersion", "2025-06-18");
        w.WriteStartObject("capabilities");
        w.WriteStartObject("tools");
        w.WriteEndObject();
        w.WriteEndObject();
        w.WriteStartObject("serverInfo");
        w.WriteString("name", options.McpServerName);
        w.WriteString("version", options.Version);
        w.WriteEndObject();
        if (options.McpInstructions is { } instructions) w.WriteString("instructions", instructions);
        w.WriteEndObject();
    });

    private string ToolsList() => Write(w =>
    {
        var schemas = OutputSchemas;
        w.WriteStartObject();
        w.WriteStartArray("tools");
        foreach (var tool in Catalogue)
        {
            w.WriteStartObject();
            w.WriteString("name", tool.Name);
            w.WriteString("description", tool.Description);
            w.WriteStartObject("inputSchema");
            w.WriteString("type", "object");
            w.WriteStartObject("properties");
            foreach (var arg in tool.Args)
            {
                w.WritePropertyName(arg.Name);
                if (arg.Schema is { Length: > 0 } schema)
                {
                    w.WriteRawValue("{" + schema + (arg.Hint is { } h ? ",\"description\":\"" + McpWire.J(h) + "\"" : "") + "}");
                    continue;
                }
                w.WriteStartObject();
                w.WriteString("type", arg.Type);
                if (arg.Hint is { } hint) w.WriteString("description", hint);
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteStartArray("required");
            foreach (var arg in tool.Args.Where(x => x.Required)) w.WriteStringValue(arg.Name);
            w.WriteEndArray();
            w.WriteEndObject();
            if (schemas.TryGetValue(tool.Name, out var output))
            {
                w.WritePropertyName("outputSchema");
                w.WriteRawValue(output);
            }
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    });

    private static string Write(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream)) write(w);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
