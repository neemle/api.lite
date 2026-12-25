namespace Neemle.ApiLite;

public sealed record McpEventType(
    string Name, string Description, McpEventDelivery Delivery, string InputSchema, string PayloadSchema)
{
    public McpToolSecurity? Security { get; init; }
}
