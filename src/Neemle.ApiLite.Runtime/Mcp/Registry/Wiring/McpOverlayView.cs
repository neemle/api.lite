using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal sealed class McpOverlayView
{
    private readonly McpToolSnapshot snapshot;
    private readonly IReadOnlyList<McpToolSpec> baseTools;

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

    internal McpRuntimeTool? Runtime(string name) =>
        snapshot.Added.TryGetValue(name, out var tool) && baseTools.All(x => x.Name != name) ? tool : null;

    internal McpToolIndex? Index(IServiceProvider services)
    {
        if (snapshot.IsEmpty) return null;
        var tools = snapshot.Compose(baseTools);
        return services.GetService<McpIndexCache>()?.For(snapshot.Version, tools) ?? new McpToolIndex(tools);
    }

    internal string ListJson(IReadOnlyDictionary<string, string> baseSchemas, IReadOnlySet<string> hidden) =>
        McpToolsListJson.Render(
            [.. snapshot.Compose(baseTools).Where(x => !hidden.Contains(x.Name) && Kept(x.Name))],
            snapshot.ComposeOutputSchemas(baseTools, baseSchemas));

    private bool Kept(string name) => Runtime(name) is not { } tool || Open(tool);
}
