namespace Neemle.ApiLite.Tests;

public sealed class TenantAccessHost(ITenantAccess access)
{
    public Task<bool> CanAccessTenant(Guid userId, Guid tenantId) => access.CanAccessTenant(userId, tenantId);

    public Task<bool> CanAccessScope(Guid userId, Guid scopeId) => access.CanAccessScope(userId, scopeId);

    public Task<Guid?> ScopeTenantId(Guid scopeId) => access.ScopeTenantId(scopeId);

    public Task<bool> CanMutateScope(Guid userId, Guid scopeId) => access.CanMutateScope(userId, scopeId);

    public Task<bool> IsTenantMember(Guid userId, Guid tenantId) => access.IsTenantMember(userId, tenantId);

    public async Task<bool> TenantOwner(Guid userId, Guid tenantId) => await access.TenantOwner(tenantId) == userId;

    public async Task<bool> TenantOwnerOrPermission(Guid userId, Guid tenantId, string permission) =>
        await access.TenantOwner(tenantId) == userId || await access.HasPermission(userId, tenantId, permission);
}
