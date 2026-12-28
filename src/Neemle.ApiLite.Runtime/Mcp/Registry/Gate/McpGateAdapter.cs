using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpGateAdapter
{
    internal static string Unauthorized(string rpcId) => AdmissionRefusal.Refused(rpcId, ApiHelpers.UnauthorizedText);

    internal static string Forbidden(string rpcId) => AdmissionRefusal.Refused(rpcId, ApiHelpers.ForbiddenText);

    internal static string NoUser(McpToolInvocation call) =>
        McpVisibility.SubjectIsNotGuid(call.Caller)
            ? McpArgumentValidation.RefusedBeforeDispatch(call.RpcId, ValidationResponse.CurrentUserNotGuid)
            : Unauthorized(call.RpcId);

    internal static async Task<string?> RefusedByStageAsync(McpToolInvocation call)
    {
        if (call.Services.GetService<IAdmissionStage>() is not { } stage) return null;
        try
        {
            var http = AdmissionRefusal.ContextOf(call.Services);
            return await stage.AdmitAsync(http) ? null : AdmissionRefusal.McpAnswer(http, call.RpcId);
        }
        catch (Exception)
        {
            call.CancellationToken.ThrowIfCancellationRequested();
            return Forbidden(call.RpcId);
        }
    }

    // absent: told that there is no IAuthorizer to ask, so the refusal is the library's own.
    internal static async Task<bool> HoldsPermissionAsync(
        McpToolInvocation call, string permission, Action? absent = null)
    {
        if (call.Services.GetService<IAuthorizer>() is { } authorizer)
            return await authorizer.HasPermissionAsync(call.Caller.UserId!, permission);
        absent?.Invoke();
        return false;
    }
}
