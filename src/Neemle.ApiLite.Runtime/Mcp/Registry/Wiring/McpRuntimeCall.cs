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
        catch (Exception)
        {
            return McpWire.ToolError(call.RpcId, FailedText);
        }
    }
}
