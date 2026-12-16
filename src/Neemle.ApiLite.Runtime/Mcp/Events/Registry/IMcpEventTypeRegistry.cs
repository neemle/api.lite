namespace Neemle.ApiLite;

public interface IMcpEventTypeRegistry
{
    long Version { get; }

    McpEventTypeSnapshot Snapshot();

    long Add(McpEventType type);

    long Remove(string name);

    long Apply(IReadOnlyList<McpEventTypeChange> batch);
}
