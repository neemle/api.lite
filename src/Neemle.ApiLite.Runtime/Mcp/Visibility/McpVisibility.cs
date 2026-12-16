namespace Neemle.ApiLite;

internal static class McpVisibility
{
    internal static Guid UserOf(McpCaller caller) =>
        Guid.TryParse(caller.UserId, out var parsed) ? parsed : Guid.Empty;

    internal static async Task<bool> Allows(McpToolAccess access, McpToolInvocation call) =>
        access.Kind switch
        {
            McpAccessKind.Public => true,
            McpAccessKind.Authenticated => UserOf(call.Caller) != Guid.Empty,
            McpAccessKind.Permission => UserOf(call.Caller) != Guid.Empty
                && await McpGateAdapter.HoldsPermissionAsync(call, access.PermissionName!),
            _ => false,
        };

    internal static async Task<bool> Listed(McpToolAccess access, bool resourceBound, McpToolInvocation call)
    {
        if (resourceBound) return UserOf(call.Caller) != Guid.Empty;
        try
        {
            return await Allows(access, call);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
