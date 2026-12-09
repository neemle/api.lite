using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class ScopeRootAuditAttackTests
{
    [Fact]
    public void Scope_hook_does_not_guarantee_a_tenant_for_denial_audit()
    {
        const string declarations = """
            [assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(GateAccess))]
            """;

        const string member = """
            [RequirePermission("p")]
            [AuditPermissionDenial("entity", "read")]
            [Get("x/{scopeId}")]
            public Task<IResult> A(Guid scopeId) => null!;
            """;

        var run = GateHost.Run(member, declarations: declarations);

        Assert.Contains(run.Diagnostics, d => d.Id == "APILITE018");
    }
}
