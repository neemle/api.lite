namespace Neemle.ApiLite;

public sealed record McpEventType(
    string Name, string Description, McpEventDelivery Delivery, string InputSchema, string PayloadSchema)
{
    // The constructor the generated declarations call: the access beside the five published parts.
    public McpEventType(
        string name, string description, McpEventDelivery delivery, string inputSchema, string payloadSchema,
        McpToolSecurity? security)
        : this(name, description, delivery, inputSchema, payloadSchema) => Security = security;

    public McpToolSecurity? Security { get; init; }
}
