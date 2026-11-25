namespace Neemle.Api.Lite;

public interface IPermissionDenialAudit
{
    Task RecordAsync(PermissionDenialAudit audit);
}
