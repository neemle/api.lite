namespace Neemle.ApiLite;

internal static class McpHiddenCall
{
    // unasked: told of the refusal the library answers in place of an argument error, for a tool the caller's list does
    // not hold. What the admission stage answered, or a visibility hook decided, is the application's.
    internal static async Task<string?> RefusedAsync(
        McpVisibleRequest request, McpToolInvocation call, bool invalid, Func<McpToolInvocation, Task> unasked)
    {
        if (invalid && !await McpVisibleTools.ListedAsync(request, call)) return await RefusalAsync(call, unasked);
        if (!McpVisibleTools.Hooked(call.Services)) return null;
        var kept = await McpVisibleTools.KeptAsync(request, [call.Name]);
        return kept.Contains(call.Name) ? null : await RefusalAsync(call, null);
    }

    private static async Task<string> RefusalAsync(McpToolInvocation call, Func<McpToolInvocation, Task>? unasked)
    {
        var anonymous = McpVisibility.UserOf(call.Caller) == Guid.Empty
            && !McpVisibility.SubjectIsNotGuid(call.Caller);
        if (!anonymous && await McpGateAdapter.RefusedByStageAsync(call) is { } staged) return staged;
        if (unasked is not null) await unasked(call);
        return anonymous ? McpGateAdapter.Unauthorized(call.RpcId) : McpGateAdapter.Forbidden(call.RpcId);
    }
}
