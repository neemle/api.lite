namespace Neemle.ApiLite;

public interface IPermissionDenialAudit
{
    Task RecordAsync(PermissionDenialAudit audit);
}
