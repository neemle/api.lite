using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpEraRouter
{
    private const int RequestedLimit = 64;

    // The order of record (UC-041, APIL-86): Origin (403), the version in the header (-32022), the required headers when
    // that decided the modern era (-32020), authentication (401), the media type (415), the body read once, the version
    // in _meta (-32022), then, for a modern request, the version header when only the body made it modern, the headers
    // against the body (-32020), what a modern body must be (400: -32700, -32600, -32602) and the routing. Nothing that
    // needs the body runs before authentication.
    internal static async Task<IResult> ServeAsync(
        HttpContext context, McpEras eras, McpModernMethodTable methods, Func<HttpContext, McpCaller?> authenticate,
        Func<McpCaller, McpEraPeek, Task<IResult>> serveLegacy)
    {
        if (!McpOriginPolicy.Allows(context)) return ApiHelpers.Forbidden();
        var header = context.Request.Headers.GetCommaSeparatedValues(McpJsonRpc.ProtocolVersionHeader);
        var byHeader = McpEraDecision.Decide(eras, header, null, metaRead: false);
        if (byHeader.Verdict == McpEraVerdict.Refused) return Unsupported("null", eras, byHeader.Requested);
        var headersChecked = byHeader.Verdict == McpEraVerdict.Modern;
        var events = EventsOffered(context);
        if (headersChecked && McpRequestHeaderChecks.FirstMissing(context.Request.Headers, events) is { } absent)
            return McpRequestHeaderChecks.Missing(absent, "null");
        if (authenticate(context) is not { } caller) return ApiHelpers.Unauthorized();
        if (!context.Request.HasJsonContentType())
            return ApiHelpers.Error(StatusCodes.Status415UnsupportedMediaType, "request body must be JSON");
        using var peek = await McpEraPeek.ReadAsync(context);
        peek.ThrowIfReadFailed();
        var decision = McpEraDecision.Decide(eras, header, peek.MetaVersion, metaRead: true);
        if (decision.Verdict == McpEraVerdict.Refused) return Unsupported(peek.Id, eras, decision.Requested);
        if (decision.Verdict != McpEraVerdict.Modern) return await serveLegacy(caller, peek);
        // Only the body made it modern: the version header is no modern marker, so it is the one that is missing or invalid.
        if (!headersChecked) return McpRequestHeaderChecks.Missing(McpJsonRpc.ProtocolVersionHeader, peek.Id);
        if (McpRequestHeaderChecks.FirstMismatch(context.Request.Headers, peek, events) is { } mismatch)
            return McpRequestHeaderChecks.Mismatch(mismatch, peek.Id);
        return McpModernBodyChecks.Refusal(peek)
            ?? await McpJsonRpc.ServeFramedAsync(
                context, peek.Document, (method, root, id) => ServeModernAsync(context, methods, caller, method, root, id));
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
            : Task.FromResult(McpEraResult.MethodNotFound(id, method));

    private static bool EventsOffered(HttpContext context) =>
        context.RequestServices.GetService<ApiLiteOptions>() is { } options
        && McpEventsGate.Offered(context.RequestServices, options);

    private static IResult Unsupported(string id, McpEras eras, string? requested) => McpEraResult.Json(
        StatusCodes.Status400BadRequest, McpRpcFrame.Write(id, "error", writer =>
        {
            writer.WriteNumber("code", McpJsonRpc.UnsupportedProtocolVersionCode);
            writer.WriteString("message", "Unsupported protocol version");
            writer.WriteStartObject("data");
            writer.WriteStartArray("supported");
            foreach (var version in McpEraDecision.Supported(eras)) writer.WriteStringValue(version);
            writer.WriteEndArray();
            if (!string.IsNullOrEmpty(requested)) writer.WriteString("requested", Capped(requested));
            writer.WriteEndObject();
        }));
}
