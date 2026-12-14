namespace Neemle.ApiLite;

public interface ITenantAccess
{
    Task<Guid?> TenantOwner(Guid tenantId);

    Task<bool> IsTenantMember(Guid userId, Guid tenantId);

    Task<bool> HasPermission(Guid userId, Guid tenantId, string permission);

    Task<bool> CanAccessTenant(Guid userId, Guid tenantId);

    Task<bool> CanAccessScope(Guid userId, Guid scopeId);

    Task<bool> CanMutateScope(Guid userId, Guid scopeId);

    Task<Guid?> ScopeTenantId(Guid scopeId);
}
