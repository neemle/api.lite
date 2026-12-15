using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DeclaredDenialAuditTests
{
    private const string Member =
        "[Authorize] [RequirePermission(\"p\")] [AuditPermissionDenial(\"entity\", \"read\")] [Get(\"x/{tenantId}\")] "
        + "public Task<IResult> A(Guid tenantId) => null!;";

    private const string Service = "global::Neemle.ApiLite.IPermissionDenialAudit";

    private static readonly string Declared = TenantDeclarations.Access + TenantDeclarations.DenialAudit;

    [Fact(DisplayName = "[APIL-199] APILITE018: a well formed audit on a host that declares no audit service is "
                        + "refused with that reason, and no audit service is required at start-up")]
    public void An_audit_without_a_declared_service_is_refused()
    {
        var run = ModelRestRun.Run(Member, TenantDeclarations.Access, "");
        var registration = ModelRestRun.Registration(Member, TenantDeclarations.Access, "");

        var reported = Assert.Single(run.Diagnostics, d => d.Id == "APILITE018");

        Assert.Equal(
            "Action 'A' (route 'x/{tenantId}') carries an invalid permission-denial audit declaration: the host "
            + "declares no [assembly: ApiLiteDenialAudit] service to file the row with. The audit is part of the "
            + "generated permission-denial branch, so an ambiguous or provenance-free declaration is refused "
            + "instead of compiling without the promised audit.",
            reported.GetMessage());
        Assert.DoesNotContain("PermissionDenialAudit", registration, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-199] with the service declared the endpoint calls the declared method and start-up "
                        + "requires the declared service")]
    public void A_declared_service_is_called_and_required()
    {
        var endpoints = ModelRestRun.Endpoints(Member, Declared, "");
        var registration = ModelRestRun.Registration(Member, Declared, "");

        Assert.Contains(
            "await ctx.RequestServices.GetRequiredService<" + Service + ">().Record("
            + "global::System.Guid.Parse(__uid), __tenantId, \"entity\", global::System.Guid.Empty, \"read\");",
            endpoints, StringComparison.Ordinal);
        Assert.Contains("typeof(" + Service + ")", registration, StringComparison.Ordinal);
    }
}
