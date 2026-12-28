namespace Neemle.ApiLite;

internal static class McpVisibility
{
    internal static Guid UserOf(McpCaller caller) =>
        Guid.TryParse(caller.UserId, out var parsed) ? parsed : Guid.Empty;

    internal static bool SubjectIsNotGuid(McpCaller caller) =>
        caller.UserId is { } subject && !Guid.TryParse(subject, out _);

    internal static async Task<bool> Allows(
        McpToolAccess access, McpToolInvocation call, McpPermissionMemo? memo = null, Action? absent = null) =>
        access.Kind switch
        {
            McpAccessKind.Public => true,
            McpAccessKind.Authenticated => UserOf(call.Caller) != Guid.Empty,
            McpAccessKind.Permission => UserOf(call.Caller) != Guid.Empty
                && await (memo?.AskAsync(call, access.PermissionName!)
                    ?? McpGateAdapter.HoldsPermissionAsync(call, access.PermissionName!, absent)),
            _ => false,
        };

    internal static async Task<bool> Listed(
        McpToolAccess access, bool resourceBound, McpToolInvocation call, McpPermissionMemo? memo = null)
    {
        if (resourceBound) return UserOf(call.Caller) != Guid.Empty;
        try
        {
            call.CancellationToken.ThrowIfCancellationRequested();
            return await Allows(access, call, memo);
        }
        catch (Exception)
        {
            call.CancellationToken.ThrowIfCancellationRequested();
            return false;
        }
    }
}
