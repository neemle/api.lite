using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class ModelMcpNoLeftoversTests
{
    private const string Removed = @"McpPermission|PermissionDenialAudit|\bAudit\(";

    private const string Tools = """
        [Authorize]
        public class LeftTools
        {
            [RequirePermission("p")]
            [AuditPermissionDenial("item", "write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("l.audit", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Audited(Guid tenantId) => Act.Run();

            [RequirePermission("p")]
            [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
            [McpTool("l.scope", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Scoped(Guid scopeId) => Act.Run();
        }
        """;

    [Fact(DisplayName = "the generated host and registration of the permission fixture name none of the removed "
        + "runtime pieces")]
    public void The_permission_fixture_names_no_removed_piece()
    {
        var built = ModelMcpPermissionHosts.Shared.Value;

        Assert.DoesNotMatch(Removed, built.Tools);
        Assert.DoesNotContain("IPermissionDenialAudit", built.RegistrationText, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the generated host and registration of the model fixtures the gate tests use name none of "
        + "the removed runtime pieces")]
    public void The_gate_fixtures_name_no_removed_piece()
    {
        var source = ModelMcpHosts.Source(Tools.Replace("{TOOL}", ModelMcpRun.Tool, StringComparison.Ordinal));

        var built = ModelMcpRun.Compile(source);

        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        Assert.DoesNotMatch(Removed, built.Tools);
        Assert.DoesNotContain("IPermissionDenialAudit", built.RegistrationText, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the start-up requirements name the declared audit service and the root model service, never "
        + "the removed audit service")]
    public void The_registration_requires_the_declared_services()
    {
        var text = ModelMcpPermissionHosts.Shared.Value.RegistrationText;

        Assert.Contains("PmAudit", text, StringComparison.Ordinal);
        Assert.Contains("PmAccess", text, StringComparison.Ordinal);
        Assert.Contains("IAuthorizer", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a removed piece the matcher looks for is found where it is emitted")]
    public void The_matcher_finds_what_it_looks_for()
    {
        Assert.Matches(Removed, "await McpPermission.AskAsync(x)");
        Assert.Matches(Removed, "await Audit(__pat, a)");
        Assert.Matches(Removed, "new PermissionDenialAudit()");
        Assert.Matches(Removed, "IPermissionDenialAudit");
    }
}
