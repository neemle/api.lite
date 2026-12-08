using System.Collections.Frozen;

namespace Neemle.ApiLite;

// One immutable state of the registry overlay. It never changes after it is built: a request that holds it sees the
// same overlay for its whole life, whatever the registry does meanwhile. Added holds the runtime tools, Replaced the
// specs that replace generated tools (by the generated tool's name), Removed the names of generated tools taken out.
public sealed class McpToolSnapshot
{
    internal static readonly McpToolSnapshot Empty = new(
        0,
        FrozenDictionary<string, McpRuntimeTool>.Empty,
        FrozenDictionary<string, McpRuntimeTool>.Empty,
        FrozenSet<string>.Empty);

    internal McpToolSnapshot(
        long version, IReadOnlyDictionary<string, McpRuntimeTool> added,
        IReadOnlyDictionary<string, McpRuntimeTool> replaced, IReadOnlySet<string> removed)
    {
        Version = version;
        Added = added;
        Replaced = replaced;
        Removed = removed;
    }

    public long Version { get; }

    public IReadOnlyDictionary<string, McpRuntimeTool> Added { get; }

    public IReadOnlyDictionary<string, McpRuntimeTool> Replaced { get; }

    public IReadOnlySet<string> Removed { get; }

    public bool IsEmpty => Added.Count == 0 && Replaced.Count == 0 && Removed.Count == 0;

    // The effective catalogue in ordinal order of name: the generated tools without the removed ones and with the
    // replaced specs, and the runtime tools. A runtime tool that shares a name with a generated tool is ignored (the
    // generated one stands), so a name is never listed twice. With an empty overlay it returns the base list ITSELF,
    // so a host that never uses the registry is served exactly what it was served before it existed.
    public IReadOnlyList<McpToolSpec> Compose(IReadOnlyList<McpToolSpec> baseCatalogue)
    {
        ArgumentNullException.ThrowIfNull(baseCatalogue);
        if (IsEmpty) return baseCatalogue;
        var names = new HashSet<string>(StringComparer.Ordinal);
        var composed = new List<McpToolSpec>();
        foreach (var spec in baseCatalogue)
        {
            names.Add(spec.Name);
            if (Removed.Contains(spec.Name)) continue;
            composed.Add(Replaced.TryGetValue(spec.Name, out var replacement) ? replacement.Spec : spec);
        }

        composed.AddRange(Added.Where(x => !names.Contains(x.Key)).Select(x => x.Value.Spec));
        composed.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return composed;
    }

    // The output schemas that go with Compose: the generated ones minus the removed tools', a replacement's schema
    // when it carries one (none keeps the generated tool's), and the runtime tools' (not those that share a name with
    // a generated tool: that one stands). An empty overlay returns the base dictionary itself.
    public IReadOnlyDictionary<string, string> ComposeOutputSchemas(
        IReadOnlyList<McpToolSpec> baseCatalogue, IReadOnlyDictionary<string, string> baseSchemas)
    {
        ArgumentNullException.ThrowIfNull(baseCatalogue);
        ArgumentNullException.ThrowIfNull(baseSchemas);
        if (IsEmpty) return baseSchemas;
        var names = baseCatalogue.Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
        var composed = baseSchemas.Where(x => !Removed.Contains(x.Key))
            .ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        foreach (var (name, tool) in Replaced)
            if (tool.OutputSchema is not null) composed[name] = tool.OutputSchema;
        foreach (var (name, tool) in Added)
            if (tool.OutputSchema is not null && !names.Contains(name)) composed[name] = tool.OutputSchema;
        return composed;
    }
}
