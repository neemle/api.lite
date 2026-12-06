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
    public static string? TenancyRefusal;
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
        TenancyRefusal = null;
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
        public Task<bool> HasPermissionAsync(string userId, string permission, Guid? tenantId)
        {
            Order.Add("permission");
            Asked.Add($"{userId}|{permission}|{tenantId}");
            return Task.FromResult(Decide(userId, permission, tenantId));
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
