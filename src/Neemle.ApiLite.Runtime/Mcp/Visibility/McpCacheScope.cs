using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpCacheScope
{
    internal const string Shared = "public";

    internal const string PerCaller = "private";

    internal static string Of(McpHost host, IServiceProvider services)
    {
        var snapshot = services.GetService<IMcpToolRegistry>()?.Snapshot() ?? McpToolSnapshot.Empty;
        var same = host.BaseTools.Where(tool => !snapshot.Removed.Contains(tool.Name))
                .All(tool => host.AccessRows.TryGetValue(tool.Name, out var row) && ForEveryCaller(row))
            && snapshot.Added.Values.All(McpOverlayView.Open);
        return same ? Shared : PerCaller;
    }

    private static bool ForEveryCaller(McpGeneratedToolAccess row) =>
        !row.ResourceBound && row.Access.Kind == McpAccessKind.Public;
}
