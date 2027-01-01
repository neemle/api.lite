using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class DenialAuditEntity
{
    internal static EndpointDenialAudit? Filed(ApiGenerator.Action action, ModelHookPlan? plan) =>
        ApiGenerator.DenialAuditRefusal(action, plan) is null ? Declared(action, plan) : null;

    internal static EndpointDenialAudit? Declared(ApiGenerator.Action action, ModelHookPlan? plan)
    {
        if (action.PermissionDenialAudits.IsDefaultOrEmpty) return null;
        var declared = action.PermissionDenialAudits[0];
        return new EndpointDenialAudit(
            declared.EntityType!, declared.Attempted!, Id(declared, plan), Parameter(declared, plan));
    }

    internal static CsExpression Id(ApiGenerator.PermissionDenialAuditDeclaration audit, ModelHookPlan? plan) =>
        audit.EntityIdRouteParameter is not { } name
            ? EndpointEmit.GlobalTypeReference("System.Guid").Member("Empty")
            : Hooks(audit, plan) ? EndpointEmit.HookId(plan!) : Cs.Id(EndpointEmit.AuditLocal(name));

    internal static string? Parameter(ApiGenerator.PermissionDenialAuditDeclaration audit, ModelHookPlan? plan) =>
        Hooks(audit, plan) ? null : audit.EntityIdRouteParameter;

    private static bool Hooks(ApiGenerator.PermissionDenialAuditDeclaration audit, ModelHookPlan? plan) =>
        plan is not null && audit.EntityIdRouteParameter is { } name
        && ModelHooks.IsGuid(plan.Own.IdType) && ModelHooks.Hooks(plan, name);
}
