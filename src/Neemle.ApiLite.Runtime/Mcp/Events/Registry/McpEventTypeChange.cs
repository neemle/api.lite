namespace Neemle.ApiLite;

public sealed record McpEventTypeChange(McpEventTypeChangeKind Kind, string? Name, McpEventType? Type)
{
    public static McpEventTypeChange Add(McpEventType type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return new McpEventTypeChange(McpEventTypeChangeKind.Add, type.Name, type);
    }

    public static McpEventTypeChange Remove(string name) => new(McpEventTypeChangeKind.Remove, name, null);
}
