using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Neemle.ApiLite;

internal static class McpRuntimeCall
{
    internal const string FailedText = "Tool execution failed";

    internal static async Task<string> Run(McpRuntimeTool tool, McpToolInvocation call)
    {
        try
        {
            return await tool.Handler!(call);
        }
        catch (Exception failure)
        {
            call.Services.GetService<ILoggerFactory>()?.CreateLogger(typeof(McpHost).FullName!)
                .LogError(failure, "MCP runtime tool {Tool} failed", call.Name);
            return McpWire.ToolError(call.RpcId, FailedText);
        }
    }
}
