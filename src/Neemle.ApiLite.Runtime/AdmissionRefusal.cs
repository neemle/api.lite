using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// What an admission stage that returned false leaves behind, for REST and MCP alike. A stage that refuses may answer
// the request itself (a status, a body); then its answer stands. A stage that refuses and writes nothing would leave
// the default 200 with an empty body, which reads as success: the library answers 403 Forbidden for it.
public static class AdmissionRefusal
{
    // True when the response is exactly what a request that nothing has answered looks like: not started, status
    // still 200, no Content-Length, nothing in a body that can be inspected. A header the stage set does not count.
    public static bool Unanswered(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var response = ctx.Response;
        return !response.HasStarted
            && response.StatusCode == StatusCodes.Status200OK
            && response.ContentLength is null
            && !(response.Body.CanSeek && response.Body.Length > 0);
    }

    // The request an MCP call belongs to: the one the HTTP context accessor holds, else a context the library invents
    // (a host that calls the generated dispatcher outside a request), marked so a refusal on it is never mistaken for
    // an answer the stage gave the caller.
    public static HttpContext ContextOf(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetService<IHttpContextAccessor>()?.HttpContext ?? Detached(services);
    }

    // The text an MCP tool call is answered with when the stage refused: the Forbidden tool error, or "" when the stage
    // answered the HTTP response itself (McpJsonRpc.ServeAsync then writes nothing over it).
    public static string McpAnswer(HttpContext ctx, string rpcId)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.Items.ContainsKey(DetachedKey) || Unanswered(ctx) ? Refused(rpcId, ApiHelpers.ForbiddenText) : "";
    }

    // The tool error a gate answers an MCP call with: kind Forbidden, the REST text of the refusal.
    internal static string Refused(string rpcId, string text) =>
        McpWire.ToolError(rpcId, text, McpWire.BuildToolErrorEnvelope(OutcomeErrorKind.Forbidden, text));

    private const string DetachedKey = "Neemle.ApiLite.AdmissionRefusal.Detached";

    private static HttpContext Detached(IServiceProvider services)
    {
        var ctx = new DefaultHttpContext { RequestServices = services };
        ctx.Items[DetachedKey] = true;
        return ctx;
    }
}
