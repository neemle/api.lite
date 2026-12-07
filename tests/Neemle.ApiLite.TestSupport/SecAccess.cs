namespace Neemle.ApiLite.Tests;

// A tenant-access double that models tenants for the [SEC] suites: a user belongs to the tenants and scopes it was
// given, and every question asked is logged, so a test can prove a gate asked (or never asked) and what it was told.
internal sealed class SecAccess : ITenantAccess
{
    public HashSet<(Guid User, Guid Tenant)> Access { get; } = [];

    public HashSet<(Guid User, Guid Tenant)> Members { get; } = [];

    public Dictionary<Guid, Guid> Owners { get; } = [];

    public HashSet<(Guid User, Guid Scope)> ScopeReaders { get; } = [];

    public HashSet<(Guid User, Guid Scope)> ScopeWriters { get; } = [];

    public Dictionary<Guid, Guid> ScopeTenants { get; } = [];

    public List<string> Calls { get; } = [];

    public Task<Guid?> TenantOwner(Guid tenantId)
    {
        Calls.Add("TenantOwner:" + tenantId);
        return Task.FromResult(Owners.TryGetValue(tenantId, out var owner) ? owner : (Guid?)null);
    }

    public Task<bool> IsTenantMember(Guid userId, Guid tenantId)
    {
        Calls.Add("IsTenantMember:" + tenantId);
        return Task.FromResult(Members.Contains((userId, tenantId)));
    }

    public Task<bool> HasPermission(Guid userId, Guid tenantId, string permission)
    {
        Calls.Add("HasPermission:" + tenantId + ":" + permission);
        return Task.FromResult(false);
    }

    public Task<bool> CanAccessTenant(Guid userId, Guid tenantId)
    {
        Calls.Add("CanAccessTenant:" + tenantId);
        return Task.FromResult(Access.Contains((userId, tenantId)));
    }

    public Task<bool> CanAccessScope(Guid userId, Guid scopeId)
    {
        Calls.Add("CanAccessScope:" + scopeId);
        return Task.FromResult(ScopeReaders.Contains((userId, scopeId)));
    }

    public Task<bool> CanMutateScope(Guid userId, Guid scopeId)
    {
        Calls.Add("CanMutateScope:" + scopeId);
        return Task.FromResult(ScopeWriters.Contains((userId, scopeId)));
    }

    public Task<Guid?> ScopeTenantId(Guid scopeId)
    {
        Calls.Add("ScopeTenantId:" + scopeId);
        return Task.FromResult(ScopeTenants.TryGetValue(scopeId, out var tenant) ? tenant : (Guid?)null);
    }
}
