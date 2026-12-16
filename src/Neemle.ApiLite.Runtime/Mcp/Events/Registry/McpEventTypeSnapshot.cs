using System.Collections.Frozen;

namespace Neemle.ApiLite;

public sealed class McpEventTypeSnapshot
{
    internal static readonly McpEventTypeSnapshot Empty = new(
        0, new Dictionary<string, McpEventType>(McpEventNames.Comparer).ToFrozenDictionary(McpEventNames.Comparer));

    internal McpEventTypeSnapshot(long version, IReadOnlyDictionary<string, McpEventType> types)
    {
        Version = version;
        Types = types;
    }

    public long Version { get; }

    public IReadOnlyDictionary<string, McpEventType> Types { get; }

    public bool IsEmpty => Types.Count == 0;

    public IReadOnlyList<McpEventType> Ordered() => [.. Types.Values.OrderBy(x => x.Name, McpEventNames.Comparer)];
}
