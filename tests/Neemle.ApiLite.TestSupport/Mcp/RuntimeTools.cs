namespace Neemle.ApiLite.Tests;

internal static class RuntimeTools
{
    internal static McpRuntimeTool Public(string name, string? output, string? argument)
    {
        McpToolArgumentSpec[] args = argument is null ? [] : [new("arg", "object", false, null, Schema: argument)];
        return new McpRuntimeTool(
            new McpToolSpec(name, "a tool", args), output, new McpToolSecurity(McpToolAccess.Public),
            call => Task.FromResult(McpWire.ToolText(call.RpcId, "ran")));
    }
}
