using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal sealed class McpOverlayView
{
    private readonly McpToolSnapshot snapshot;
    private readonly IReadOnlyList<McpToolSpec> baseTools;
    private IReadOnlyList<McpToolSpec>? composed;

    private McpOverlayView(McpToolSnapshot snapshot, IReadOnlyList<McpToolSpec> baseTools)
    {
        this.snapshot = snapshot;
        this.baseTools = baseTools;
    }

    internal static McpOverlayView Of(IServiceProvider? services, IReadOnlyList<McpToolSpec> baseTools)
    {
        var registry = services?.GetService<IMcpToolRegistry>();
        return new(registry is null ? McpToolSnapshot.Empty : registry.Snapshot(), baseTools);
    }

    internal static bool Open(McpRuntimeTool tool) =>
        tool.Security!.Access.Kind == McpAccessKind.Public && tool.Security.Gate is null;

    internal IReadOnlyList<McpToolSpec> Tools => composed ??= snapshot.Compose(baseTools);

    internal bool SameForEveryCaller(IReadOnlyDictionary<string, McpGeneratedToolAccess> rows) =>
        baseTools.Where(tool => !snapshot.Removed.Contains(tool.Name))
            .All(tool => rows.TryGetValue(tool.Name, out var row) && McpCacheScope.ForEveryCaller(row))
        && snapshot.Added.Values.All(Open);

    internal McpRuntimeTool? Runtime(string name) =>
        snapshot.Added.TryGetValue(name, out var tool) && baseTools.All(x => x.Name != name) ? tool : null;

    internal McpToolIndex? Index(IServiceProvider services)
    {
        if (snapshot.IsEmpty) return null;
        var tools = Tools;
        return services.GetService<McpIndexCache>()?.For(snapshot.Version, tools) ?? new McpToolIndex(tools);
    }

    internal string ListJson(IReadOnlyDictionary<string, string> baseSchemas, IReadOnlySet<string> hidden) =>
        McpToolsListJson.Render(
            [.. Tools.Where(x => !hidden.Contains(x.Name))], snapshot.ComposeOutputSchemas(baseTools, baseSchemas));
}
