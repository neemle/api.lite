namespace Neemle.ApiLite;

public interface ITenantAccess
{
    Task<Guid?> TenantOwner(Guid tenantId);

    Task<bool> IsTenantMember(Guid userId, Guid tenantId);

    Task<bool> HasPermission(Guid userId, Guid tenantId, string permission);

    Task<bool> CanAccessTenant(Guid userId, Guid tenantId);

    Task<bool> CanAccessProject(Guid userId, Guid projectId);

    Task<bool> CanMutateProject(Guid userId, Guid projectId);

    Task<Guid?> ProjectTenantId(Guid projectId);
}
