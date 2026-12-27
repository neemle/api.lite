namespace Neemle.ApiLite;

internal static class McpRegistryGate
{
    internal static bool NeedsUser(McpRuntimeTool? tool) =>
        tool is not null && tool.Security!.Access.Kind != McpAccessKind.Public;

    internal static Task<string?> RefusedAsync(McpRuntimeTool tool, McpToolInvocation call) =>
        RefusedAsync(tool.Security!, call);

    // unasked: told of the one refusal here that no code of the application decided, that of a caller with no user id
    // where the access needs one. Nobody is asked about such a caller.
    internal static async Task<string?> RefusedAsync(
        McpToolSecurity security, McpToolInvocation call, Func<McpToolInvocation, Task>? unasked = null)
    {
        if (!await HostAdmitsAsync(security.Gate, call)) return McpGateAdapter.Forbidden(call.RpcId);
        if (await McpGateAdapter.RefusedByStageAsync(call) is { } refused) return refused;
        if (await AllowsAsync(security.Access, call)) return null;
        if (unasked is not null && McpVisibility.UserOf(call.Caller) == Guid.Empty) await unasked(call);
        return McpGateAdapter.Forbidden(call.RpcId);
    }

    // Gate and Access alone, for work that runs outside a request: an admission stage has no request to judge.
    internal static async Task<bool> AdmitsAsync(McpToolSecurity security, McpToolInvocation call) =>
        await HostAdmitsAsync(security.Gate, call) && await AllowsAsync(security.Access, call);

    private static async Task<bool> AllowsAsync(McpToolAccess access, McpToolInvocation call)
    {
        try
        {
            return await McpVisibility.Allows(access, call);
        }
        catch (Exception)
        {
            call.CancellationToken.ThrowIfCancellationRequested();
            return false;
        }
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
            call.CancellationToken.ThrowIfCancellationRequested();
            return false;
        }
    }
}
