namespace Neemle.ApiLite.Tests;

// Records every permission denial the generated endpoints hand to the host.
internal sealed class SecRecordingAudit : IPermissionDenialAudit
{
    public List<PermissionDenialAudit> Rows { get; } = [];

    public Task RecordAsync(PermissionDenialAudit audit)
    {
        Rows.Add(audit);
        return Task.CompletedTask;
    }
}
