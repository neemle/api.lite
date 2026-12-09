namespace Neemle.ApiLite;

internal static class McpRegistryGate
{
    internal static bool NeedsUser(McpRuntimeTool? tool) =>
        tool is not null && tool.Security!.Access.Kind != McpAccessKind.Public;

    internal static async Task<string?> RefusedAsync(McpRuntimeTool tool, McpToolInvocation call)
    {
        var security = tool.Security!;
        if (!await HostAdmitsAsync(security.Gate, call)) return McpGateAdapter.Forbidden(call.RpcId);
        if (await McpGateAdapter.RefusedByStageAsync(call) is { } refused) return refused;
        var access = security.Access;
        if (access.Kind == McpAccessKind.Permission
            && !await McpGateAdapter.HoldsPermissionAsync(call, access.PermissionName!))
            return McpGateAdapter.Forbidden(call.RpcId);
        return null;
    }

    private static async Task<bool> HostAdmitsAsync(Func<McpToolInvocation, Task<bool>>? gate, McpToolInvocation call)
    {
        if (gate is null) return true;
        try
        {
            return await gate(call);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
