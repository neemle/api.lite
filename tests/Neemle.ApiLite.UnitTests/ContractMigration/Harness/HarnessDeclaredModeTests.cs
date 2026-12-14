using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-192: the declared form of the MCP security helpers, written over declared models (tenantId, and scopeId under it)
// and called through CallOn. These rows prove the declared form emits the model gates.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class HarnessDeclaredModeTests
{
    private static readonly Guid User = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantA = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TenantB = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid ScopeA = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly Guid Item = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private static string Tenant(Guid id) => $$"""{"tenantId":"{{id}}"}""";

    [Fact(DisplayName = "AC2: the declared fixture asks the model's Reach and holds no host admission: a permitted "
        + "caller runs the tool and Access shows the question")]
    public void A_permitted_caller_runs_through_the_model_gate()
    {
        Reset();

        var answer = CallOn(DeclaredFixture, "access.tenant", Tenant(TenantA), User.ToString());

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(1, McpSecurityFixtures.Ran);
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);
        Assert.Equal(["access", "stage", "action"], Order);
        Assert.Contains("CanAccessTenant(", DeclaredFixture.Tools, StringComparison.Ordinal);
        Assert.DoesNotContain("AdmitTenancy(", DeclaredFixture.Tools, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC2: a caller the model refuses gets the masked answer and the action does not run")]
    public void A_refused_caller_gets_the_masked_answer()
    {
        Reset();
        CanTenant = false;

        var answer = CallOn(DeclaredFixture, "access.tenant", Tenant(TenantA), User.ToString());

        Assert.True(answer.IsError, answer.Wire);
        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal(0, McpSecurityFixtures.Ran);
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);
        Assert.Equal(["access"], Order);
    }

    [Fact(DisplayName = "[APIL-199] the declared fixture compiles with no error, and its variant compiles over the "
        + "declared head")]
    public void The_declared_fixture_and_a_variant_compile()
    {
        Assert.DoesNotContain(DeclaredFixture.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);

        var variant = Compile(DeclaredVariant("""
            [Authorize]
            public class OneTool
            {
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("one.tool", Description = "one", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> One(Guid tenantId) => Act.Run();
            }
            """));

        Assert.DoesNotContain(variant.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        Assert.Contains("CanAccessTenant(", variant.Tools, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-199] a scope whose parent the service does not answer is refused, and the denial row of "
        + "a refused scope root names the scope")]
    public void An_unparented_scope_is_refused_and_a_denial_names_the_scope()
    {
        var scope = $$"""{"scopeId":"{{ScopeA}}"}""";
        Reset();
        var unparented = CallOn(DeclaredFixture, "access.scope", scope, User.ToString());
        Assert.True(unparented.IsError, unparented.Wire);
        Assert.Equal([$"CanAccessScope|{User}|{ScopeA}", $"ScopeTenantId|{ScopeA}"], Access);
        Assert.Equal(0, McpSecurityFixtures.Ran);

        var arguments = $$"""{"tenantId":"{{TenantB}}","scopeId":"{{ScopeA}}","itemId":"{{Item}}"}""";
        Reset();
        ScopeTenant = TenantA;
        Decide = (_, _, tenant) => tenant != TenantA;
        var refused = CallOn(DeclaredFixture, "scope.audit", arguments, User.ToString());
        Assert.True(refused.IsError, refused.Wire);
        Assert.Equal(
            new PermissionDenialAudit(User, TenantA, ScopeA, "item", Item, "write"), Assert.Single(Denials));
    }
}
