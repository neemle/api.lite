using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpGateAdapter
{
    internal static string Unauthorized(string rpcId) => AdmissionRefusal.Refused(rpcId, ApiHelpers.UnauthorizedText);

    internal static string Forbidden(string rpcId) => AdmissionRefusal.Refused(rpcId, ApiHelpers.ForbiddenText);

    internal static async Task<string?> RefusedByStageAsync(McpToolInvocation call)
    {
        if (call.Services.GetService<IAdmissionStage>() is not { } stage) return null;
        var http = AdmissionRefusal.ContextOf(call.Services);
        return await stage.AdmitAsync(http) ? null : AdmissionRefusal.McpAnswer(http, call.RpcId);
    }

    internal static async Task<bool> HoldsPermissionAsync(McpToolInvocation call, string permission)
    {
        if (call.Services.GetService<IAuthorizer>() is not { } authorizer) return false;
        var asked = await McpPermission.AskAsync(authorizer, call.Caller.UserId!, permission, []);
        return asked.Allowed;
    }
}
