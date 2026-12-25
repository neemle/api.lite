using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpEventsGate
{
    internal static bool Offered(IServiceProvider services, ApiLiteOptions options) =>
        options.Mcp.Events && options.Mcp.Eras.HasFlag(McpEras.Modern)
        && services.GetService<IMcpEventTypeRegistry>() is not null;

    internal static McpModernHandler Guard(McpModernHandler handler) => call =>
        Offered(call.Http.RequestServices, call.Http.RequestServices.GetRequiredService<ApiLiteOptions>())
            ? handler(call)
            : Task.FromResult(McpEraResult.MethodNotFound(call.Id, call.Method));
}
