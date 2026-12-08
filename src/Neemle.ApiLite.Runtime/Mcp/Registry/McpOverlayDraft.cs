using System.Collections.Frozen;

namespace Neemle.ApiLite;

// The working copy of one batch: the changes apply to it in order, each checked against what the earlier ones left, and
// the first refusal throws away the whole copy. Only a copy that took every change is built into a snapshot.
internal sealed class McpOverlayDraft
{
    private readonly HashSet<string> baseNames;
    private readonly Dictionary<string, McpRuntimeTool> added;
    private readonly Dictionary<string, McpRuntimeTool> replaced;
    private readonly HashSet<string> removed;

    private McpOverlayDraft(McpToolSnapshot from, HashSet<string> baseNames)
    {
        this.baseNames = baseNames;
        added = new Dictionary<string, McpRuntimeTool>(from.Added, StringComparer.Ordinal);
        replaced = new Dictionary<string, McpRuntimeTool>(from.Replaced, StringComparer.Ordinal);
        removed = new HashSet<string>(from.Removed, StringComparer.Ordinal);
    }

    // The snapshot after the batch, one Version above the current one, or the current snapshot itself for an empty
    // batch (nothing changes, so nothing is published). Throws McpRegistryException for a batch that cannot apply.
    internal static McpToolSnapshot Next(
        McpToolSnapshot current, IReadOnlyList<McpToolChange> batch, HashSet<string> baseNames)
    {
        if (batch.Count == 0) return current;
        var draft = new McpOverlayDraft(current, baseNames);
        foreach (var change in batch) draft.Apply(change);
        return new McpToolSnapshot(
            current.Version + 1,
            draft.added.ToFrozenDictionary(StringComparer.Ordinal),
            draft.replaced.ToFrozenDictionary(StringComparer.Ordinal),
            draft.removed.ToFrozenSet(StringComparer.Ordinal));
    }

    private void Apply(McpToolChange? change)
    {
        switch (change?.Kind)
        {
            case McpToolChangeKind.Add: Add(change.Tool); break;
            case McpToolChangeKind.Replace: Replace(change.Tool); break;
            case McpToolChangeKind.Remove: Remove(change.Name); break;
            default: throw McpToolValidation.Refused(change?.Name, "was given a change that is missing or unknown");
        }
    }

    private void Add(McpRuntimeTool? tool)
    {
        var name = McpToolValidation.Surface(tool);
        McpToolValidation.RuntimeParts(name, tool!);
        if (baseNames.Contains(name))
            throw McpToolValidation.Refused(name, "is a generated tool: Replace changes it, Add does not");
        if (!added.TryAdd(name, tool!)) throw McpToolValidation.Refused(name, "is already registered");
    }

    private void Replace(McpRuntimeTool? tool)
    {
        var name = McpToolValidation.Surface(tool);
        if (added.ContainsKey(name))
        {
            McpToolValidation.RuntimeParts(name, tool!);
            added[name] = tool!;
            return;
        }

        if (!baseNames.Contains(name))
            throw McpToolValidation.Refused(name, "is neither a runtime tool nor a generated tool");
        if (removed.Contains(name)) throw McpToolValidation.Refused(name, "was removed and cannot be replaced");
        McpToolValidation.BaseParts(name, tool!);
        replaced[name] = tool!;
    }

    private void Remove(string? name)
    {
        if (name is not null && added.Remove(name)) return;
        if (name is null || !baseNames.Contains(name) || removed.Contains(name))
            throw McpToolValidation.Refused(name, "is not registered, so it cannot be removed");
        replaced.Remove(name);
        removed.Add(name);
    }
}
