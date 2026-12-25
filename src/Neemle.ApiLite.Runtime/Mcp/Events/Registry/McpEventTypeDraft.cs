using System.Collections.Frozen;

namespace Neemle.ApiLite;

internal sealed class McpEventTypeDraft
{
    private const string Unknown = "was given a change that is missing or unknown";

    private readonly Dictionary<string, McpEventType> types;
    private readonly McpEventDelivery enabled;

    private McpEventTypeDraft(McpEventTypeSnapshot from, McpEventDelivery enabled)
    {
        types = new Dictionary<string, McpEventType>(from.Types, McpEventNames.Comparer);
        this.enabled = enabled;
    }

    internal static McpEventTypeSnapshot Next(
        McpEventTypeSnapshot current, IReadOnlyList<McpEventTypeChange?> batch, McpEventDelivery enabled)
    {
        if (batch.Count == 0) return current;
        var draft = new McpEventTypeDraft(current, enabled);
        foreach (var change in batch) draft.Apply(change);
        return new McpEventTypeSnapshot(current.Version + 1, draft.types.ToFrozenDictionary(McpEventNames.Comparer));
    }

    private void Apply(McpEventTypeChange? change)
    {
        switch (change?.Kind)
        {
            case McpEventTypeChangeKind.Add: Add(change.Type); break;
            case McpEventTypeChangeKind.Remove: Remove(change.Name); break;
            default: throw McpEventTypeValidation.Refused(change?.Name, Unknown);
        }
    }

    private void Add(McpEventType? type)
    {
        McpEventTypeValidation.Check(type, enabled);
        if (types.TryGetValue(type!.Name, out var existing))
            throw McpEventTypeValidation.Collision(type.Name, existing.Name);
        types.Add(type.Name, type);
    }

    private void Remove(string? name)
    {
        if (name is null || !types.Remove(name))
            throw McpEventTypeValidation.Refused(name, "is not registered, so it cannot be removed");
    }
}
