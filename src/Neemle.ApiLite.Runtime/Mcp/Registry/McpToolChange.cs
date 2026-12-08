namespace Neemle.ApiLite;

public sealed record McpToolChange(McpToolChangeKind Kind, string? Name, McpRuntimeTool? Tool)
{
    public static McpToolChange Add(McpRuntimeTool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return new McpToolChange(McpToolChangeKind.Add, tool.Spec.Name, tool);
    }

    public static McpToolChange Replace(McpRuntimeTool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return new McpToolChange(McpToolChangeKind.Replace, tool.Spec.Name, tool);
    }

    public static McpToolChange Remove(string name) => new(McpToolChangeKind.Remove, name, null);

    // The registry's own copy of the change: the tool is copied (see McpRuntimeTool.Owned), the rest is immutable.
    internal McpToolChange Owned() => this with { Tool = Tool?.Owned() };
}
