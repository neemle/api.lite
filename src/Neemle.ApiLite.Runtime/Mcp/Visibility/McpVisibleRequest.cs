namespace Neemle.ApiLite;

internal sealed record McpVisibleRequest(
    McpOverlayView View, IReadOnlyDictionary<string, McpGeneratedToolAccess> Rows, McpCaller Caller,
    IServiceProvider Services, string Id)
{
    internal McpPermissionMemo Memo { get; } = new();

    internal CancellationToken Token => McpHost.RequestAborted(Services);

    internal McpToolInvocation Invocation(string name) => new(name, Services, Caller, Id, default, Token);

    internal bool OpenToAll(string name) =>
        View.Runtime(name) is { } tool
            ? McpOverlayView.Open(tool)
            : Rows.TryGetValue(name, out var row) && McpCacheScope.ForEveryCaller(row);
}
