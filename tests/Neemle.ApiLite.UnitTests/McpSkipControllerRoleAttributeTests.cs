// APIL-27 QA F1 (round 3), over the declared form (APIL-198): a gate attribute on a tool of a controller that skips the
// resource gates is still asked on MCP. docs/concepts.md (step 2). The gate row goes red when the wrapper stops asking
// the gate the host declared for a skip controller; the model's default Reach question is not asked beside a gate.
using Microsoft.AspNetCore.Http;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpSkipControllerRoleAttributeTests
{
    private static readonly Guid User = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantA = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TenantB = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid ScopeA = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private static readonly string TenantArguments = $$"""{"tenantId":"{{TenantA}}"}""";
    private static readonly string ScopeArguments = $$"""{"scopeId":"{{ScopeA}}"}""";

    private sealed record Seen(Guid? Tenant, Guid? Scope);

    // The fixture's compile helper cannot load an [ApiController] class (the registration refers to the generated
    // OpenApi type), so this one runs the four generators; the declared facts are what the stage reads.
    private static readonly Lazy<Built> Skipping = new(() => PortedDeclaredFixtures.LoadAll(
        PortedDeclaredFixtures.WithFacts(DeclaredVariant("""
            [Authorize]
            [ApiController("skipped", SkipResourceGates = true)]
            public class SkippedRoles
            {
                [SecOwner]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("skip.owner", Description = "d", Mask = "m", View = typeof(ThingView),
                    Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Owner(Guid tenantId) => Act.Run();

                [SecScopeMutate]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("skip.mutate", Description = "d", Mask = "m", View = typeof(ThingView),
                    Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Mutate(Guid scopeId) => Act.Run();
            }
            """)),
        "SecSkip"));

    // One tools/call of the skip controller by an authenticated caller; the stage records the facts it is shown.
    private static (Answer Answer, List<Seen> Seen) Run(string tool, string arguments)
    {
        var seen = new List<Seen>();
        StageAnswer = http =>
        {
            var facts = RequestFacts.Of(http);
            seen.Add(new Seen(facts.TenantId, facts.ScopeId));
            return true;
        };
        var answer = CallOn(Skipping.Value, tool, arguments, User.ToString(), new Setup(new DefaultHttpContext()));
        return (answer, seen);
    }

    [Fact(DisplayName = "[SEC][APIL-27][APIL-198] a tool with a tenant gate of a skip controller is still asked its "
        + "gate, and the default Reach question is not asked beside it")]
    public void A_tenant_role_attribute_on_a_skipping_controller_is_asked()
    {
        Reset();
        Owner = TenantB;
        var (refused, seenRefused) = Run("skip.owner", TenantArguments);
        Assert.True(refused.IsError, refused.Wire);
        Assert.Equal("Forbidden", refused.Text);
        Assert.Equal([$"TenantOwner|{TenantA}"], Access);
        Assert.Empty(seenRefused);
        Assert.Equal(["access"], Order);
        Assert.Equal(0, McpSecurityFixtures.Ran);

        Reset();
        Owner = User;
        var (admitted, seenAdmitted) = Run("skip.owner", TenantArguments);
        Assert.False(admitted.IsError, admitted.Wire);
        Assert.Equal([$"TenantOwner|{TenantA}"], Access);
        Assert.Equal(["access", "stage", "action"], Order);
        Assert.Equal([new Seen(TenantA, null)], seenAdmitted);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][APIL-198] a tool with a scope gate of a skip controller is still asked its "
        + "gate, and the default Reach question is not asked beside it")]
    public void A_scope_role_attribute_on_a_skipping_controller_is_asked()
    {
        Reset();
        CanMutate = false;
        var (refused, seenRefused) = Run("skip.mutate", ScopeArguments);
        Assert.True(refused.IsError, refused.Wire);
        Assert.Equal("Forbidden", refused.Text);
        Assert.Equal([$"CanMutateScope|{User}|{ScopeA}"], Access);
        Assert.Empty(seenRefused);
        Assert.Equal(["access"], Order);
        Assert.Equal(0, McpSecurityFixtures.Ran);

        Reset();
        CanMutate = true;
        ScopeTenants[ScopeA] = TenantA;
        var (admitted, seenAdmitted) = Run("skip.mutate", ScopeArguments);
        Assert.False(admitted.IsError, admitted.Wire);
        Assert.Equal([$"CanMutateScope|{User}|{ScopeA}", $"ScopeTenantId|{ScopeA}"], Access);
        Assert.Equal(["access", "access", "stage", "action"], Order);
        Assert.Equal([new Seen(TenantA, ScopeA)], seenAdmitted);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-199] a gated tool of a skip controller whose parent resolves to none is refused "
        + "before the stage and the action")]
    public void A_gated_tool_of_a_skipping_controller_with_no_parent_is_refused()
    {
        Reset();
        CanMutate = true;
        var (refused, seen) = Run("skip.mutate", ScopeArguments);
        Assert.True(refused.IsError, refused.Wire);
        Assert.Equal("Forbidden", refused.Text);
        Assert.Equal([$"CanMutateScope|{User}|{ScopeA}", $"ScopeTenantId|{ScopeA}"], Access);
        Assert.Empty(seen);
        Assert.Equal(["access", "access"], Order);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }
}
