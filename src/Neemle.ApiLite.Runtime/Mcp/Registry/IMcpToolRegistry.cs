namespace Neemle.ApiLite;

// The runtime overlay over a host's generated MCP catalogue: tools added at run time, specs of generated tools
// replaced, generated tools removed. The generated catalogue stays the base and is never owned by the registry.
// Every mutation returns the new Version; a refused one throws McpRegistryException and publishes nothing. A request
// reads Snapshot() once and works from that one immutable snapshot for its whole life.
public interface IMcpToolRegistry
{
    long Version { get; }

    McpToolSnapshot Snapshot();

    long Add(McpRuntimeTool tool);

    long Replace(McpRuntimeTool tool);

    long Remove(string name);

    // The changes apply in order, all or none, and move Version by exactly one.
    long Apply(IReadOnlyList<McpToolChange> batch);
}
