// What this file shows
//   What this version of the package still asks of a host, in the smallest form that works:
//   - Http: the helper the generated endpoints call to answer an Outcome<T> (ToResult) and the two refusals they write
//     themselves (Unauthorized, Forbidden). ApiLiteDemo.csproj points the generated code at it (ApiLiteApiHelpers).
//   - IOpenStage / OpenStage: the admission stage every generated action awaits after authentication; this one admits
//     every request (ApiLiteAccountStage).
//   - DemoMcp: the [McpToolHost] class. The generator completes it with the tool catalogue (GeneratedCatalogue) and the
//     typed dispatcher (GeneratedTool); this file adds the JSON-RPC endpoint around them (initialize, tools/list,
//     tools/call) and the two hooks every host declares (Audit, AdmitAccount), here as no-ops.
//   A later version of the package ships all three, and this file goes away.

using System.Text;
using System.Text.Json;
using Neemle.Api.Lite;

namespace ApiLiteDemo;

public static class Http
{
    public static IResult Unauthorized() => Fail(401, "Unauthorized");

    public static IResult Forbidden() => Fail(403, "Forbidden");

    public static IResult ToResult<T>(Outcome<T> outcome, Func<T?, IResult> ok) =>
        outcome.Error is { } e
            ? Fail(e.Kind switch
            {
                OutcomeErrorKind.NotFound => 404,
                OutcomeErrorKind.Forbidden => 403,
                OutcomeErrorKind.Conflict => 409,
                _ => 400,
            }, e.Message)
            : ok(outcome.Value);

    private static IResult Fail(int status, string message) =>
        Results.Json(new ErrorBody(message), DemoJson.Default.ErrorBody, statusCode: status);
}

public interface IOpenStage
{
    Task<bool> AdmitAsync(HttpContext ctx);
}

public sealed class OpenStage : IOpenStage
{
    public Task<bool> AdmitAsync(HttpContext ctx) => Task.FromResult(true);
}

public sealed record DemoToken(string Name);

[ApiController]
[McpToolHost]
public partial class DemoMcp
{
    private static readonly IReadOnlyList<McpToolSpec> Catalogue = GeneratedCatalogue();

    [Post("/mcp")]
    public async Task<IResult> Rpc(HttpContext ctx)
    {
        JsonDocument doc;
        try { doc = await JsonDocument.ParseAsync(ctx.Request.Body); }
        catch (JsonException) { return Results.Text(McpWire.RpcError("null", -32700, "Parse error"), "application/json"); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out var idElement))
                return Results.StatusCode(202);
            var id = idElement.GetRawText();
            var method = root.TryGetProperty("method", out var m) ? m.GetString() : null;
            return Results.Text(method switch
            {
                "initialize" => McpWire.Envelope(id, "{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{\"tools\":{}},\"serverInfo\":{\"name\":\"apilite-demo\",\"version\":\"0.1.0\"}}"),
                "tools/list" => McpWire.Envelope(id, ToolsList()),
                "tools/call" => await Call(root, id, ctx.RequestServices),
                _ => McpWire.RpcError(id, -32601, $"Method not found: {method}"),
            }, "application/json");
        }
    }

    private async Task<string> Call(JsonElement root, string id, IServiceProvider services)
    {
        if (!root.TryGetProperty("params", out var p) || p.ValueKind != JsonValueKind.Object
            || !p.TryGetProperty("name", out var nameElement) || nameElement.GetString() is not { } name)
            return McpWire.RpcError(id, -32602, "Invalid params: 'name' is required");
        var tool = Catalogue.FirstOrDefault(t => t.Name == name);
        if (tool.Name is null) return McpWire.RpcError(id, -32601, $"Unknown MCP tool: {name}");
        var a = p.TryGetProperty("arguments", out var argumentsElement) ? argumentsElement : default;
        var required = tool.Args.Where(x => x.Required).Select(x => new McpArgumentValidation.McpRequiredArgument(x.Name, x.SatisfiedBy)).ToList();
        var refused = McpArgumentValidation.Validate(name, [.. tool.Args.Select(x => x.Name)], McpArgs.ArgumentNames(a))
            ?? McpArgumentValidation.ValidateNoDuplicates(name, McpArgs.ArgumentNames(a))
            ?? McpArgumentValidation.ValidateRequired(name, required, McpArgs.ArgumentKinds(a))
            ?? McpArgumentValidation.ValidateKinds(name, McpArgumentValidation.Contracts(tool), McpArgs.ArgumentKinds(a));
        if (refused is not null) return McpArgumentValidation.RefusedBeforeDispatch(id, refused);
        return await GeneratedTool(name, services, new DemoToken("demo"), id, Guid.Empty, a)!;
    }

    private static string ToolsList()
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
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
                    w.WriteStartObject(arg.Name);
                    w.WriteString("type", arg.Type);
                    if (arg.Hint is { } hint) w.WriteString("description", hint);
                    w.WriteEndObject();
                }
                w.WriteEndObject();
                w.WriteStartArray("required");
                foreach (var arg in tool.Args.Where(x => x.Required)) w.WriteStringValue(arg.Name);
                w.WriteEndArray();
                w.WriteEndObject();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private Task Audit(DemoToken token, Guid scope, Guid subScope, string entityType, Guid entityId, string action) =>
        Task.CompletedTask;

    private Task<string?> AdmitAccount(
        IServiceProvider sp, string rpcId, Guid userId, McpAccountScopeClass scope,
        string? firstArg, string? secondArg, string? kind, string? idValue) =>
        Task.FromResult<string?>(null);
}
