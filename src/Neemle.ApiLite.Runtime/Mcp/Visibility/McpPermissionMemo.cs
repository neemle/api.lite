namespace Neemle.ApiLite;

internal sealed class McpPermissionMemo
{
    private readonly Dictionary<(string? User, string Permission), Task<bool>> asked = [];

    internal Task<bool> AskAsync(McpToolInvocation call, string permission)
    {
        var key = (call.Caller.UserId, permission);
        if (!asked.TryGetValue(key, out var answer))
            asked[key] = answer = McpGateAdapter.HoldsPermissionAsync(call, permission);
        return answer;
    }
}
