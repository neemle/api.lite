using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

public static class McpJsonRpc
{
    public const string ProtocolVersion = "2025-06-18";

    internal const string ModernProtocolVersion = "2026-07-28";

    internal const string ProtocolVersionHeader = "MCP-Protocol-Version";

    internal const string ProtocolVersionMetaKey = "io.modelcontextprotocol/protocolVersion";

    // A request-scoped StrongBox<int> under this key counts the request body parses (a test seam: no entry, no counting).
    internal const string ParseCountItem = "Neemle.ApiLite.Mcp.ParseCount";

    internal const int MethodNotFoundCode = -32601;

    internal const int InvalidParamsCode = -32602;

    internal const int UnsupportedProtocolVersionCode = -32022;

    public const string ToolNameRequired = "Invalid params: 'name' is required";

    public static Task<IResult> ServeAsync(
        HttpContext ctx, Func<string?, JsonElement, string, Task<string>> answer, Action<string>? onRequestId = null) =>
        ServeAsync(ctx, () => RequestBody.ReadDeclaredAsync(ctx.Request, ctx.RequestAborted), answer, onRequestId);

    internal static Task<IResult> ServeAsync(
        HttpContext ctx, Func<Task<byte[]?>> readBody, Func<string?, JsonElement, string, Task<string>> answer,
        Action<string>? onRequestId = null) =>
        ServeFramedAsync(ctx, readBody, Framed(answer), onRequestId);

    // The same framing over a request body the caller has already parsed (null: no body, or one that does not parse).
    internal static Task<IResult> ServeAsync(
        HttpContext ctx, JsonDocument? document, Func<string?, JsonElement, string, Task<string>> answer,
        Action<string>? onRequestId = null) =>
        ServeFramedAsync(ctx, document, Framed(answer), onRequestId);

    internal static async Task<IResult> ServeFramedAsync(
        HttpContext ctx, Func<Task<byte[]?>> readBody, Func<string?, JsonElement, string, Task<IResult>> answer,
        Action<string>? onRequestId = null)
    {
        using var document = ParseBody(ctx, await readBody());
        return await ServeFramedAsync(ctx, document, answer, onRequestId);
    }

    // The one place a request body is parsed. The caller owns the document it returns; null means a parse error
    // (-32700): no body, or one that is not JSON.
    internal static JsonDocument? ParseBody(HttpContext ctx, byte[]? body)
    {
        if (body is null) return null;
        if (ctx.Items.TryGetValue(ParseCountItem, out var count)) Interlocked.Increment(ref ((StrongBox<int>)count!).Value);
        return Parsed(body);
    }

    internal static JsonDocument? Parsed(ReadOnlyMemory<byte> json)
    {
        try { return JsonDocument.Parse(json); }
        catch (JsonException) { return null; }
    }

    internal static async Task<IResult> ServeFramedAsync(
        HttpContext ctx, JsonDocument? doc, Func<string?, JsonElement, string, Task<IResult>> answer,
        Action<string>? onRequestId = null)
    {
        if (FramingFlaw(doc) is { } flaw) return Json(McpWire.RpcError("null", flaw.Code, flaw.Message));
        var root = doc!.RootElement;
        TryMethod(root, out var method);
        var id = McpRpcId.Read(root, scalarOnly: false);
        if (id is null)
        {
            try { await answer(method, root, "null"); } catch { }
            // A notification has no answer of its own. It is accepted (202) unless the HTTP response has already
            // been answered, by an admission stage (401, 403, 429 and the like): that answer is left as it is.
            return AdmissionRefusal.Unanswered(ctx)
                ? Results.StatusCode(StatusCodes.Status202Accepted)
                : Results.Empty;
        }
        onRequestId?.Invoke(id);
        return await answer(method, root, id);
    }

    // The one judgement of what the framing cannot serve: no document or text that is not valid (-32700), then no
    // object, a method that is neither a string nor null, or a method, id or params._meta sent twice (-32600). Null: the
    // request can be framed. The legacy era answers a flaw with HTTP 200, the modern era with 400.
    internal static (int Code, string Message)? FramingFlaw(JsonDocument? doc)
    {
        if (doc is null || !JsonText.IsWellFormed(doc.RootElement)) return (-32700, "Parse error");
        var root = doc.RootElement;
        return root.ValueKind == JsonValueKind.Object && TryMethod(root, out _)
            && TwiceInRequest(root, ["method", "id"], ["_meta"]) is null
                ? null
                : (-32600, "Invalid Request");
    }

    private static Func<string?, JsonElement, string, Task<IResult>> Framed(
        Func<string?, JsonElement, string, Task<string>> answer) =>
        async (method, root, id) =>
        {
            var answered = RepeatedEnvelope(method, root, id) ?? await answer(method, root, id);
            // An empty answer means something else (an admission stage) already answered the HTTP response: write
            // nothing.
            return answered.Length == 0 ? Results.Empty : Json(answered);
        };

    internal static string? RepeatedEnvelope(string? method, JsonElement root, string id) =>
        method == "tools/call" && RepeatedParameter(root, "name", "arguments") is { } twice
            ? McpArgumentValidation.RefusedBeforeDispatch(id, McpArgs.RepeatedMember($"'{twice}'"))
            : null;

    internal static string? RepeatedParameter(JsonElement root, params string[] members) =>
        TwiceInRequest(root, ["params"], members);

    private static string? TwiceInRequest(JsonElement root, string[] own, string[] ofParams)
    {
        root.TryGetProperty("params", out var parameters);
        return Twice(root, own) ?? Twice(parameters, ofParams);
    }

    internal static string? Twice(JsonElement element, params string[] members) =>
        McpArgumentValidation.Repeated(McpArgs.ArgumentNames(element)).FirstOrDefault(name => members.Contains(name));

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

    // The method is a string; an absent or null method is no method (Route answers it -32601). Any other kind is an
    // invalid request, not something GetString can be asked of.
    private static bool TryMethod(JsonElement root, out string? method)
    {
        method = null;
        if (!root.TryGetProperty("method", out var m) || m.ValueKind == JsonValueKind.Null) return true;
        if (m.ValueKind != JsonValueKind.String) return false;
        method = m.GetString();
        return true;
    }

    private static IResult Json(string body) => Results.Text(body, "application/json");
}
