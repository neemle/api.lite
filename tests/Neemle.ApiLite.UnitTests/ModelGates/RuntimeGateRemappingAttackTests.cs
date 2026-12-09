using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class RuntimeGateRemappingAttackTests
{
    [Fact]
    public void Remapped_owner_gate_must_not_silently_become_scope_access()
    {
        const string declarations = """
            [assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(GateAccess))]
            [assembly: ApiLiteGate(typeof(Neemle.ApiLite.RequireTenantOwnerAttribute),
                Model = "scopeId", Method = nameof(GateAccess.OrgAdmin))]
            """;

        const string member = """
            [Authorize]
            [RequireTenantOwner]
            [Get("x/{scopeId}")]
            public Task<IResult> A(Guid scopeId) => null!;
            """;

        var run = GateHost.Run(member, declarations: declarations);
        var text = run.Text("ApiLite.Endpoints.g.cs");

        Assert.True(
            run.Diagnostics.Any(d => d.Id is "APILITE004" or "APILITE020")
            || text.Contains(".TenantOwner(", StringComparison.Ordinal),
            "The action must be rejected or its owner gate must run.");
    }
}
