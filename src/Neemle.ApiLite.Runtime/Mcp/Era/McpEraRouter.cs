using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal static class McpEraRouter
{
    private const int RequestedLimit = 64;

    internal static async Task<IResult> ServeAsync(
        HttpContext context, McpEras eras, McpModernMethodTable methods, Func<HttpContext, McpCaller?> authenticate,
        Func<McpCaller, Func<Task<byte[]?>>, Task<IResult>> serveLegacy)
    {
        var header = context.Request.Headers.GetCommaSeparatedValues(McpJsonRpc.ProtocolVersionHeader);
        var byHeader = McpEraDecision.Decide(eras, header, null, metaRead: false);
        if (byHeader.Verdict == McpEraVerdict.Refused) return Unsupported("null", eras, byHeader.Requested);
        if (authenticate(context) is not { } caller) return ApiHelpers.Unauthorized();
        if (!context.Request.HasJsonContentType())
            return ApiHelpers.Error(StatusCodes.Status415UnsupportedMediaType, "request body must be JSON");
        var body = new McpRequestBody(context);
        var peek = await McpEraPeek.ReadAsync(body);
        var decision = McpEraDecision.Decide(eras, header, peek.MetaVersion, metaRead: true);
        if (decision.Verdict == McpEraVerdict.Refused) return Unsupported(peek.Id, eras, decision.Requested);
        return decision.Verdict == McpEraVerdict.Modern
            ? await McpJsonRpc.ServeFramedAsync(
                context, body.ReadAsync, (method, root, id) => ServeModernAsync(context, methods, caller, method, root, id))
            : await serveLegacy(caller, body.ReadAsync);
    }

    internal static string Capped(string requested)
    {
        if (requested.Length <= RequestedLimit) return requested;
        return requested[..(char.IsHighSurrogate(requested[RequestedLimit - 1]) ? RequestedLimit - 1 : RequestedLimit)];
    }

    private static Task<IResult> ServeModernAsync(
        HttpContext context, McpModernMethodTable methods, McpCaller caller, string? method, JsonElement root, string id) =>
        methods.TryGet(method, out var handler)
            ? handler(new McpModernCall(context, method!, id, root, caller))
            : Task.FromResult(McpEraResult.Json(
                StatusCodes.Status404NotFound,
                McpWire.RpcError(id, McpJsonRpc.MethodNotFoundCode, $"Method not found: {method}")));

    private static IResult Unsupported(string id, McpEras eras, string? requested)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            writer.WriteRawValue(id);
            writer.WriteStartObject("error");
            writer.WriteNumber("code", McpJsonRpc.UnsupportedProtocolVersionCode);
            writer.WriteString("message", "Unsupported protocol version");
            writer.WriteStartObject("data");
            writer.WriteStartArray("supported");
            foreach (var version in McpEraDecision.Supported(eras)) writer.WriteStringValue(version);
            writer.WriteEndArray();
            if (!string.IsNullOrEmpty(requested)) writer.WriteString("requested", Capped(requested));
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return McpEraResult.Json(StatusCodes.Status400BadRequest, Encoding.UTF8.GetString(stream.ToArray()));
    }
}
