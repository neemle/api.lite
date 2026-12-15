namespace Neemle.ApiLite;

public interface IPermissionDenialAudit
{
    Task RecordAsync(PermissionDenialAudit audit);

    Task Record(Guid actor, Guid tenantId, string entityType, Guid entityId, string attempted) =>
        RecordAsync(new PermissionDenialAudit(actor, tenantId, null, entityType, entityId, attempted));
}
