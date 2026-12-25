using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

// What the body of a modern request must be, judged once its headers hold (MCP 2026-07-28, per-request protocol
// fields): one well-formed JSON object whose method, when present, is a string or null, and, for a request with an id,
// params._meta with the protocol version and the client capabilities. A failure is HTTP 400 with the JSON-RPC error of
// its kind. A notification is not judged for _meta, clientInfo stays optional, and the legacy path answers as before.
internal static class McpModernBodyChecks
{
    internal const string ClientCapabilitiesMetaKey = "io.modelcontextprotocol/clientCapabilities";

    private const string MetaMember = "_meta";

    internal static IResult? Refusal(McpEraPeek peek)
    {
        if (peek.Document?.RootElement is not { } root || !JsonText.IsWellFormed(root))
            return Refuse("null", -32700, "Parse error");
        if (root.ValueKind != JsonValueKind.Object || !MethodIsText(root))
            return Refuse("null", -32600, "Invalid Request");
        if (McpRpcId.Read(root, scalarOnly: false) is null) return null;
        return Missing(Member(Member(root, "params"), MetaMember)) is { } member
            ? Refuse(peek.Id, McpEventsPollAnswer.InvalidParams, "Invalid params: " + member)
            : null;
    }

    private static bool MethodIsText(JsonElement root) =>
        !root.TryGetProperty("method", out var method)
        || method.ValueKind is JsonValueKind.String or JsonValueKind.Null;

    // The first required member that is absent or of the wrong kind, or null.
    private static string? Missing(JsonElement? meta)
    {
        if (meta is not { ValueKind: JsonValueKind.Object }) return MetaMember;
        if (Member(meta, McpJsonRpc.ProtocolVersionMetaKey) is not { ValueKind: JsonValueKind.String })
            return McpJsonRpc.ProtocolVersionMetaKey;
        return Member(meta, ClientCapabilitiesMetaKey) is { ValueKind: JsonValueKind.Object }
            ? null
            : ClientCapabilitiesMetaKey;
    }

    private static JsonElement? Member(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(name, out var child)
            ? child
            : null;

    private static IResult Refuse(string id, int code, string message) =>
        McpEraResult.Json(StatusCodes.Status400BadRequest, McpWire.RpcError(id, code, message));
}
