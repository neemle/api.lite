using System.Text.Json;
using System.Text.Unicode;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

public static class McpJsonRpc
{
    public const string ProtocolVersion = "2025-06-18";

    public const string ToolNameRequired = "Invalid params: 'name' is required";

    public static async Task<IResult> ServeAsync(
        HttpContext ctx, Func<string?, JsonElement, string, Task<string>> answer, Action<string>? onRequestId = null)
    {
        var body = await ReadBodyAsync(ctx);
        if (body is null) return Json(McpWire.RpcError("null", -32700, "Parse error"));
        JsonDocument doc;
        try { doc = JsonDocument.Parse(body); }
        catch (JsonException) { return Json(McpWire.RpcError("null", -32700, "Parse error")); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Json(McpWire.RpcError("null", -32600, "Invalid Request"));
            var method = root.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String
                ? m.GetString()
                : null;
            var id = McpRpcId.Read(root, scalarOnly: false);
            if (id is null)
            {
                try { await answer(method, root, "null"); } catch { }
                return Results.StatusCode(StatusCodes.Status202Accepted);
            }
            onRequestId?.Invoke(id);
            return Json(await answer(method, root, id));
        }
    }

    // The whole body without a byte order mark, or null when it is not valid UTF-8: such a body would parse (the document
    // reads strings lazily) and then throw InvalidOperationException from the first GetString, which no caller expects.
    private static async Task<byte[]?> ReadBodyAsync(HttpContext ctx)
    {
        using var buffer = new MemoryStream();
        await ctx.Request.Body.CopyToAsync(buffer, ctx.RequestAborted);
        var bytes = buffer.ToArray();
        if (bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) bytes = bytes[3..];
        return Utf8.IsValid(bytes) ? bytes : null;
    }

    // The same framing for a host that dispatches on the typed request: it never holds the request document.
    public static Task<IResult> ServeAsync(
        HttpContext ctx, Func<McpRequest, Task<string>> answer, Action<string>? onRequestId = null) =>
        ServeAsync(ctx, (method, root, id) => answer(new McpRequest(method, id, root)), onRequestId);

    public static async Task<string> Route(
        string? method, string id, Func<string> initialize, Func<string> toolsList, Func<Task<string>> toolsCall) =>
        method switch
        {
            "initialize" => McpWire.Envelope(id, initialize()),
            "notifications/initialized" => id == "null" ? "" : McpWire.Envelope(id, "{}"),
            "ping" => McpWire.Envelope(id, "{}"),
            "tools/list" => McpWire.Envelope(id, toolsList()),
            "tools/call" => await toolsCall(),
            _ => McpWire.RpcError(id, -32601, $"Method not found: {method}"),
        };

    // Routes a typed request; a tools/call whose params name no tool is answered -32602 before toolsCall runs.
    public static Task<string> Route(
        McpRequest request, Func<string> initialize, Func<string> toolsList, Func<McpToolCall, Task<string>> toolsCall) =>
        Route(request.Method, request.Id, initialize, toolsList, () => request.TryReadToolCall(out var call)
            ? toolsCall(call)
            : Task.FromResult(McpWire.RpcError(request.Id, -32602, ToolNameRequired)));

    public static string InitializeResult(string name, string version, string? instructions) =>
        "{\"protocolVersion\":\"" + ProtocolVersion + "\",\"capabilities\":{\"tools\":{}},"
        + "\"serverInfo\":{\"name\":\"" + McpWire.J(name) + "\",\"version\":\"" + McpWire.J(version) + "\"}"
        + (instructions is null ? "" : ",\"instructions\":\"" + McpWire.J(instructions) + "\"")
        + "}";

    private static IResult Json(string body) => Results.Text(body, "application/json");
}
