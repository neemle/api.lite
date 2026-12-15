using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

// The doubles the generated MCP security fixtures call (APIL-27). The fixture assembly references this one, so a test
// reads what the wrapper did from the state below: which actions ran, who the authorizer was asked about and in what
// order
// the gates were reached.
public static class McpSecurityFixtures
{
    public static readonly List<string> Order = [];
    public static readonly List<string> Asked = [];
    public static readonly List<PermissionDenialAudit> Denials = [];
    public static int Ran;
    public static Func<string, string, Guid?, bool> Decide = (_, _, _) => true;
    public static Func<HttpContext, bool> StageAnswer = _ => true;
    public static readonly List<string> Access = [];
    public static Guid? Owner;
    public static Guid? ScopeTenant;
    public static readonly Dictionary<Guid, Guid?> ScopeTenants = [];
    public static bool Member;
    public static bool HoldsPermission;
    public static bool CanMutate;
    public static bool CanTenant = true;
    public static bool CanScope = true;
    public static readonly HashSet<Guid> DeniedTenants = [];
    public static readonly HashSet<Guid> DeniedScopes = [];

    public static void Reset()
    {
        Order.Clear();
        Asked.Clear();
        Denials.Clear();
        Ran = 0;
        Decide = (_, _, _) => true;
        StageAnswer = _ => true;
        Access.Clear();
        Owner = null;
        ScopeTenant = null;
        ScopeTenants.Clear();
        Member = false;
        HoldsPermission = false;
        CanMutate = false;
        CanTenant = true;
        CanScope = true;
        DeniedTenants.Clear();
        DeniedScopes.Clear();
    }

    public static void Reached(string gate) => Order.Add(gate);

    public sealed class Authorizer : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission)
        {
            Order.Add("permission");
            Asked.Add($"{userId}|{permission}|");
            return Task.FromResult(Decide(userId, permission, null));
        }
    }

    // The tenant-role gates: what ITenantAccess was asked, and what the fixture answers.
    public sealed class TenantAccessDouble : ITenantAccess
    {
        private static Task<T> Asked<T>(string question, T answer)
        {
            Order.Add("access");
            Access.Add(question);
            return Task.FromResult(answer);
        }

        public Task<Guid?> TenantOwner(Guid tenantId) => Asked($"TenantOwner|{tenantId}", Owner);

        public Task<bool> IsTenantMember(Guid userId, Guid tenantId) =>
            Asked($"IsTenantMember|{userId}|{tenantId}", Member);

        public Task<bool> HasPermission(Guid userId, Guid tenantId, string permission) =>
            Asked($"HasPermission|{userId}|{tenantId}|{permission}", HoldsPermission);

        public Task<bool> CanAccessTenant(Guid userId, Guid tenantId) =>
            Asked($"CanAccessTenant|{userId}|{tenantId}", CanTenant && !DeniedTenants.Contains(tenantId));

        public Task<bool> CanAccessScope(Guid userId, Guid scopeId) =>
            Asked($"CanAccessScope|{userId}|{scopeId}", CanScope && !DeniedScopes.Contains(scopeId));

        public Task<bool> CanMutateScope(Guid userId, Guid scopeId) =>
            Asked($"CanMutateScope|{userId}|{scopeId}", CanMutate);

        public Task<Guid?> ScopeTenantId(Guid scopeId) =>
            Asked($"ScopeTenantId|{scopeId}", ScopeTenants.TryGetValue(scopeId, out var own) ? own : ScopeTenant);
    }

    // The model service of the declared form (APIL-192): the same questions, in the same words, as TenantAccessDouble, so
    // a row that migrates from the Legacy fixture keeps its assertions on Access. Reach, Parent, the gates of the
    // declared host attributes and Resolve are instance methods the generated wrapper reads from the declarations.
    public sealed class DeclaredAccess
    {
        private static Task<T> Ask<T>(string question, T answer)
        {
            Order.Add("access");
            Access.Add(question);
            return Task.FromResult(answer);
        }

        public Task<bool> CanAccessTenant(Guid caller, Guid id) =>
            Ask($"CanAccessTenant|{caller}|{id}", CanTenant && !DeniedTenants.Contains(id));

        public Task<bool> CanAccessScope(Guid caller, Guid id) =>
            Ask($"CanAccessScope|{caller}|{id}", CanScope && !DeniedScopes.Contains(id));

        public Task<Guid?> ScopeTenantId(Guid id) =>
            Ask($"ScopeTenantId|{id}", ScopeTenants.TryGetValue(id, out var own) ? own : ScopeTenant);

        // No fixture tool is Resolved; the declaration is there for the shape of a LeaseVibe host.
        public Task<Guid?> TenantResolve(string kind, string idValue) => Ask($"TenantResolve|{kind}|{idValue}", (Guid?)null);

        public Task<bool> TenantPermission(Guid caller, Guid id, string permission)
        {
            Order.Add("permission");
            Asked.Add($"{caller}|{permission}|{id}");
            return Task.FromResult(Decide(caller.ToString(), permission, id));
        }

        public Task<bool> TenantOwner(Guid caller, Guid id) =>
            Ask($"TenantOwner|{id}", Owner is { } owner && owner == caller);

        public Task<bool> IsTenantMember(Guid caller, Guid id) => Ask($"IsTenantMember|{caller}|{id}", Member);

        // The owner, else the holder of the permission the attribute names: the owner is asked first and settles it.
        public async Task<bool> TenantOwnerOrPermission(Guid caller, Guid id, string permission) =>
            await TenantOwner(caller, id) || await Ask($"HasPermission|{caller}|{id}|{permission}", HoldsPermission);

        public Task<bool> CanMutateScope(Guid caller, Guid id) => Ask($"CanMutateScope|{caller}|{id}", CanMutate);
    }

    // The denial audit service of the declared form: the row the Legacy Audit receives, bound by the names the
    // declaration reads (actor, entityType, entityId, attempted and one parameter per denied model).
    public sealed class DeclaredAudit
    {
        public Task Record(Guid actor, string entityType, Guid entityId, string attempted, Guid tenantId, Guid scopeId)
        {
            Denials.Add(new PermissionDenialAudit(
                actor, tenantId, scopeId == Guid.Empty ? null : scopeId, entityType, entityId, attempted));
            return Task.CompletedTask;
        }
    }

    public sealed class Audit : IPermissionDenialAudit
    {
        public Task RecordAsync(PermissionDenialAudit audit)
        {
            Denials.Add(audit);
            return Task.CompletedTask;
        }
    }

    public sealed class Stage : IAdmissionStage
    {
        public ValueTask<bool> AdmitAsync(HttpContext ctx)
        {
            Order.Add("stage");
            return ValueTask.FromResult(StageAnswer(ctx));
        }
    }
}
