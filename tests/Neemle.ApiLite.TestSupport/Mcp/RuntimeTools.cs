namespace Neemle.ApiLite.Tests;

internal static class RuntimeTools
{
    internal static McpRuntimeTool Public(string name, string? output, string? argument)
    {
        McpToolArgumentSpec[] args = argument is null ? [] : [new("arg", "object", false, null, Schema: argument)];
        return Tool(name, output, args, McpToolAccess.Public);
    }

    internal static McpRuntimeTool Tool(
        string name, string? output, McpToolArgumentSpec[] args, McpToolAccess access) => new(
        new McpToolSpec(name, "a tool", args), output, new McpToolSecurity(access),
        call => Task.FromResult(McpWire.ToolText(call.RpcId, "ran")));
}
