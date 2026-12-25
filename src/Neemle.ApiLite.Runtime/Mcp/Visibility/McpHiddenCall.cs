namespace Neemle.ApiLite;

internal static class McpHiddenCall
{
    internal static async Task<string?> RefusedAsync(McpVisibleRequest request, McpToolInvocation call, bool invalid)
    {
        if (invalid && !await McpVisibleTools.ListedAsync(request, call)) return await RefusalAsync(call);
        if (!McpVisibleTools.Hooked(call.Services)) return null;
        var kept = await McpVisibleTools.KeptAsync(request, [call.Name]);
        return kept.Contains(call.Name) ? null : await RefusalAsync(call);
    }

    private static async Task<string> RefusalAsync(McpToolInvocation call)
    {
        if (McpVisibility.UserOf(call.Caller) == Guid.Empty && !McpVisibility.SubjectIsNotGuid(call.Caller))
            return McpGateAdapter.Unauthorized(call.RpcId);
        return await McpGateAdapter.RefusedByStageAsync(call) ?? McpGateAdapter.Forbidden(call.RpcId);
    }
}
