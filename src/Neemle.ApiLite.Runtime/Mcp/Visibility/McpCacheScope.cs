namespace Neemle.ApiLite;

internal static class McpCacheScope
{
    internal const string Shared = "public";

    internal const string PerCaller = "private";

    internal static string Of(McpHost host, IServiceProvider services) =>
        Of(McpOverlayView.Of(services, host.BaseTools), host.AccessRows, McpVisibleTools.Hooked(services));

    internal static string Of(
        McpOverlayView view, IReadOnlyDictionary<string, McpGeneratedToolAccess> rows, bool hooked) =>
        !hooked && view.SameForEveryCaller(rows) ? Shared : PerCaller;

    internal static bool ForEveryCaller(McpGeneratedToolAccess row) =>
        row.Schemes is null && !row.ResourceBound && row.Access.Kind == McpAccessKind.Public;
}
