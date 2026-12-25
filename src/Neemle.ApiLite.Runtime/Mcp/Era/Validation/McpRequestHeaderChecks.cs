using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

// What a modern request must carry in its headers and what its headers must agree with in its body (UC-041 S3).
// MCP-Protocol-Version, Mcp-Method, and Mcp-Name for a name-bearing method are required, each as exactly one header line
// whose whole raw value is used: nothing is trimmed, split on commas or compared without regard to case. Accept is never
// read: an ordinary request is never refused for it. A refusal names the header and never echoes a value.
internal static class McpRequestHeaderChecks
{
    internal const int HeaderMismatchCode = -32020;
    internal const string MethodHeader = "Mcp-Method";
    internal const string NameHeader = "Mcp-Name";

    // Header-only: the first required header that is missing or invalid, or null. It needs no body.
    internal static string? FirstMissing(IHeaderDictionary headers, bool events)
    {
        if (Single(headers, McpJsonRpc.ProtocolVersionHeader) != McpJsonRpc.ModernProtocolVersion)
            return McpJsonRpc.ProtocolVersionHeader;
        var method = Single(headers, MethodHeader);
        if (string.IsNullOrEmpty(method)) return MethodHeader;
        return NameBearing(method, events) && string.IsNullOrEmpty(Single(headers, NameHeader)) ? NameHeader : null;
    }

    // Body-dependent, on the one parsed request: the first header that disagrees with the body, or null. A body that
    // does not parse, is no object, or has no string where the header is compared is not judged here (the framing
    // answers it as it always did); the version header is already the modern version, so a differing _meta is a mismatch.
    internal static string? FirstMismatch(IHeaderDictionary headers, McpEraPeek peek, bool events)
    {
        if (peek.MetaVersion is { } meta && meta != McpJsonRpc.ModernProtocolVersion) return McpJsonRpc.ProtocolVersionHeader;
        if (peek.Document?.RootElement is not { ValueKind: JsonValueKind.Object } root) return null;
        var method = Single(headers, MethodHeader);
        if (Differs(root, "method", method)) return MethodHeader;
        var parameters = root.TryGetProperty("params", out var found) ? found : default;
        return NameBearing(method, events) && Differs(parameters, "name", Single(headers, NameHeader))
            ? NameHeader
            : null;
    }

    internal static IResult Missing(string header, string id) =>
        Refuse(id, "Missing or invalid header: " + header);

    internal static IResult Mismatch(string header, string id) =>
        Refuse(id, "Header does not match the request body: " + header);

    private static IResult Refuse(string id, string message) =>
        McpEraResult.Json(StatusCodes.Status400BadRequest, McpWire.RpcError(id, HeaderMismatchCode, message));

    private static string? Single(IHeaderDictionary headers, string name)
    {
        var values = headers[name];
        return values.Count == 1 ? values[0] : null;
    }

    private static bool NameBearing(string? method, bool events) =>
        method is "tools/call" or "resources/read" or "prompts/get"
        || (events && method is McpEventsPoll.Method or McpEventsStream.Method);

    // The member is judged only when it is a string; text that is not valid UTF-16 (a lone surrogate escape) cannot be
    // read and cannot equal a header, so it differs.
    private static bool Differs(JsonElement parent, string name, string? header)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var member)
            || member.ValueKind != JsonValueKind.String)
            return false;
        try
        {
            return !string.Equals(member.GetString(), header, StringComparison.Ordinal);
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }
}
