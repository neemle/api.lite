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
        using var lease = McpStreamSlot.TryAcquire(services.GetRequiredService<McpStreamBudget>(), call.Caller);
        if (lease is null) return McpStreamSlot.Refused(call.Http, McpListenBody.Full(call.Id));
        await using var sink = McpProgressSink.Begin(
            call.Http, token, services.GetRequiredService<ApiLiteOptions>().Mcp);
        return await sink.CompleteAsync(await McpModernToolsCall.AnswerAsync(call));
    }
}
