namespace Neemle.ApiLite;

// The access a runtime tool declares. Access is required; Gate is an optional host decision that runs in addition to
// it (true admits the call). The library keeps no resource concept: a host that needs one decides it inside Gate.
public sealed class McpToolSecurity(McpToolAccess access, Func<McpToolInvocation, Task<bool>>? gate = null)
{
    public McpToolAccess Access { get; } = access;

    public Func<McpToolInvocation, Task<bool>>? Gate { get; } = gate;
}
