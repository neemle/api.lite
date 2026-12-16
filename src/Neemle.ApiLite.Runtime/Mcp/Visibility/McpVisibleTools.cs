namespace Neemle.ApiLite;

internal static class McpVisibleTools
{
    internal static async Task<IReadOnlySet<string>> HiddenAsync(
        IReadOnlyList<McpToolSpec> tools, IReadOnlyDictionary<string, McpGeneratedToolAccess> rows,
        McpCaller caller, IServiceProvider services, string id)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tool in tools)
        {
            if (!rows.TryGetValue(tool.Name, out var row)) continue;
            var call = new McpToolInvocation(tool.Name, services, caller, id, default);
            if (!await McpVisibility.Listed(row.Access, row.ResourceBound, call)) hidden.Add(tool.Name);
        }

        return hidden;
    }
}
