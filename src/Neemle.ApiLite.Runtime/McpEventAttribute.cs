namespace Neemle.ApiLite;

// Declares an event type on the record of its payload. The host that has an [McpToolHost] registers it when the MCP
// path is mapped, with Events on. Who may see and subscribe is the [Authorize] or [RequirePermission] of the same type;
// a type with neither is refused at start-up.
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class McpEventAttribute(string name) : Attribute
{
    public string Name { get; } = name;

    public string Description { get; set; } = "";

    // Left unset, the delivery modes the host enabled (McpOptions.EventDelivery).
    public McpEventDelivery Delivery { get; set; }

    // The record of the arguments a subscription takes; left unset, an object with no member.
    public Type? Arguments { get; set; }
}
