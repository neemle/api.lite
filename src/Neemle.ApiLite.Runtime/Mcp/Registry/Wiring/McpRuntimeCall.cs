namespace Neemle.ApiLite;

internal static class McpRuntimeCall
{
    internal const string FailedText = "Tool execution failed";

    internal static async Task<string> Run(McpRuntimeTool tool, McpToolInvocation call)
    {
        if (await McpRegistryGate.RefusedAsync(tool, call) is { } refused) return refused;
        try
        {
            return await tool.Handler!(call with { Progress = McpProgressSink.For(call.Services) })
                is { Length: > 0 } answer
                ? answer
                : Failed(call);
        }
        catch (Exception)
        {
            return Failed(call);
        }
    }

    private static string Failed(McpToolInvocation call) => McpWire.ToolError(call.RpcId, FailedText);
}
