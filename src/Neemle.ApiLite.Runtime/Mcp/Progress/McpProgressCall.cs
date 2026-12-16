using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpProgressCall
{
    internal static string? Token(McpModernCall call) =>
        McpStreamRequestId.Allows(call.Id) && McpSseAccept.Allows(call.Http.Request.Headers.Accept)
            ? McpProgressToken.Read(call.Root)
            : null;

    internal static async Task<IResult> ServeAsync(McpModernCall call, string token)
    {
        var services = call.Http.RequestServices;
        using var lease = services.GetRequiredService<McpStreamBudget>().TryAcquire(call.Caller.UserId ?? "");
        if (lease is null) return Refused(call);
        await using var sink = McpProgressSink.Begin(
            call.Http, token, services.GetRequiredService<ApiLiteOptions>().Mcp);
        return await sink.CompleteAsync(await McpModernToolsCall.AnswerAsync(call));
    }

    private static IResult Refused(McpModernCall call)
    {
        call.Http.Response.Headers.RetryAfter = McpListenBody.RetryAfterSeconds;
        return McpEraResult.Json(
            StatusCodes.Status503ServiceUnavailable,
            McpWire.RpcError(call.Id, McpListenBody.RefusedCode, McpListenBody.RefusedText));
    }
}
