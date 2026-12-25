namespace Neemle.ApiLite;

internal static class McpEventVisibility
{
    internal static async Task<IReadOnlyList<McpEventType>> ListedAsync(
        McpEventTypeSnapshot snapshot, McpModernCall call)
    {
        var memo = new McpPermissionMemo();
        var listed = new List<McpEventType>();
        foreach (var type in snapshot.Ordered())
        {
            var security = type.Security!;
            var invocation = new McpToolInvocation(
                type.Name, call.Http.RequestServices, call.Caller, call.Id, default, call.Http.RequestAborted);
            if (await McpVisibility.Listed(security.Access, security.Gate is not null, invocation, memo))
                listed.Add(type);
        }

        return listed;
    }
}
