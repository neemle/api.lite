using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27 (§803 F03): the tenant-role gates REST asks of ITenantAccess are asked on MCP too, in the same position.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpRoleGateTests
{
    private static readonly Guid User = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Other = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid Tenant = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Scope = Guid.Parse("66666666-6666-6666-6666-666666666666");

    private static string Tenant_ => $$"""{"tenantId":"{{Tenant}}"}""";

    private static void AssertRefused(Answer answer)
    {
        Assert.True(answer.IsError, answer.Wire);
        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal("forbidden", answer.Kind);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] [RequireTenantOwner]: a caller who is not the owner is refused "
        + "'Forbidden' and the action does not run")]
    public void A_non_owner_is_refused()
    {
        Reset();
        Owner = Other;
        AssertRefused(Call("role.owner", Tenant_, User.ToString()));
        Assert.Equal([$"TenantOwner|{Tenant}"], Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] [RequireTenantOwner]: the owner runs the action, and a tenant "
        + "with no owner is refused")]
    public void The_owner_passes()
    {
        Reset();
        Owner = User;
        Assert.False(Call("role.owner", Tenant_, User.ToString()).IsError);
        Assert.Equal(1, McpSecurityFixtures.Ran);

        Reset();
        AssertRefused(Call("role.owner", Tenant_, User.ToString()));
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] [RequireTenantMember]: a non-member is refused and the action "
        + "does not run; a member runs")]
    public void Membership_is_asked()
    {
        Reset();
        AssertRefused(Call("role.member", Tenant_, User.ToString()));
        Assert.Equal([$"IsTenantMember|{User}|{Tenant}"], Access);

        Reset();
        Member = true;
        Assert.False(Call("role.member", Tenant_, User.ToString()).IsError);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] [RequireTenantOwnerOrPermission]: neither owner nor permission "
        + "holder is refused; either passes")]
    public void Owner_or_permission_is_asked()
    {
        Reset();
        AssertRefused(Call("role.either", Tenant_, User.ToString()));
        Assert.Equal([$"TenantOwner|{Tenant}", $"HasPermission|{User}|{Tenant}|items.either"], Access);

        Reset();
        HoldsPermission = true;
        Assert.False(Call("role.either", Tenant_, User.ToString()).IsError);

        Reset();
        Owner = User;
        Assert.False(Call("role.either", Tenant_, User.ToString()).IsError);
        Assert.Equal([$"TenantOwner|{Tenant}"], Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] [RequireScopeMutate]: a caller who may not mutate the scope is "
        + "refused and the action does not run; one who may runs")]
    public void Scope_mutation_is_asked()
    {
        var arguments = $$"""{"scopeId":"{{Scope}}"}""";
        Reset();
        AssertRefused(Call("role.mutate", arguments, User.ToString()));
        Assert.Equal([$"CanMutateScope|{User}|{Scope}"], Access);

        Reset();
        CanMutate = true;
        Assert.False(Call("role.mutate", arguments, User.ToString()).IsError);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] the role gate sits after the tenancy admission and before the stage")]
    public void The_role_gate_is_between_tenancy_and_stage()
    {
        Reset();
        Owner = User;
        Call("role.owner", Tenant_, User.ToString());
        Assert.Equal(["tenancy", "access", "stage", "action"], Order);

        Reset();
        TenancyRefusal = "tenant not admitted";
        var refused = Call("role.owner", Tenant_, User.ToString());
        Assert.Equal("tenant not admitted", refused.Text);
        Assert.Equal(["tenancy"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] an anonymous caller is refused 'Unauthorized' before the role "
        + "gate is asked")]
    public void Authentication_precedes_the_role_gate()
    {
        Reset();
        var answer = Call("role.owner", Tenant_, null);

        Assert.Equal("Unauthorized", answer.Text);
        Assert.Empty(Order);
        Assert.Empty(Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] REST parity: a role attribute without [Authorize] gates "
        + "nothing, on REST and on MCP")]
    public void A_role_attribute_alone_is_not_a_gate()
    {
        Reset();
        var answer = Call("role.noauth", Tenant_, null);

        Assert.False(answer.IsError, answer.Wire);
        Assert.Empty(Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] REST pin: a tenant-role attribute without [Authorize] has no gate on "
        + "REST either (a latent REST gap, not widened here)")]
    public void REST_ignores_a_role_attribute_without_authorize()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "RolePin" + Guid.NewGuid().ToString("N"),
                [GeneratorCompileHarness.Parse("""
                    using System;
                    using System.Threading.Tasks;
                    using Microsoft.AspNetCore.Http;
                    using Neemle.ApiLite;
                    namespace RolePin;
                    [ApiController("tenants/{tenantId}")]
                    public class C
                    {
                        [Get("x")]
                        [RequireTenantOwner]
                        public Task<IResult> X(Guid tenantId) => Task.FromResult(Results.Ok());
                    }
                    """)],
                GeneratorCompileHarness.PlatformReferences(), nullable: false),
            new Generator.ApiGenerator());

        var endpoints = run.Text("ApiLite.Endpoints.g.cs");
        Assert.Contains("MapGet", endpoints, StringComparison.Ordinal);
        Assert.DoesNotContain("TenantOwner", endpoints, StringComparison.Ordinal);
        Assert.DoesNotContain("IAuthenticator", endpoints, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] a role gate on a tool with no required Guid tenant argument is "
        + "APILITE035, naming the tool")]
    public void A_role_gate_without_a_tenant_is_reported()
    {
        var built = Compile(Variant("""
            [Authorize]
            public class T
            {
                [RequireTenantMember]
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("t.member", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Member() => Act.Run();

                [RequireScopeMutate]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("t.mutate", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Mutate(Guid tenantId) => Act.Run();
            }
            """));

        var reported = built.Diagnostics.Where(d => d.Id == "APILITE035").Select(d => d.GetMessage()).ToList();
        Assert.Equal(2, reported.Count);
        Assert.Contains(reported, m => m.Contains("t.member", StringComparison.Ordinal)
            && m.Contains("TenantArg", StringComparison.Ordinal));
        Assert.Contains(reported, m => m.Contains("t.mutate", StringComparison.Ordinal)
            && m.Contains("ScopeArg", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "[SEC][APIL-27][QA-R1] a role gate on a tenant or scope argument that is a text, or an "
        + "optional Guid, is APILITE035: the gate asks about a required Guid")]
    public void A_role_gate_on_a_loose_id_argument_is_reported()
    {
        var built = Compile(Variant("""
            [Authorize]
            public class T
            {
                [RequireTenantMember]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("t.text", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Text(string tenantId) => Act.Run();

                [RequireTenantOwner]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId", AbsentReason = "fixture")]
                [McpTool("t.optional", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Optional(Guid? tenantId = null) => Act.Run();

                [RequireScopeMutate]
                [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId")]
                [McpTool("t.scopetext", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> ScopeText(string scopeId) => Act.Run();

                [RequireScopeMutate]
                [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId", AbsentReason = "fixture")]
                [McpTool("t.scopeoptional", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> ScopeOptional(Guid? scopeId = null) => Act.Run();
            }
            """));

        var reported = built.Diagnostics.Where(d => d.Id == "APILITE035").Select(d => d.GetMessage()).ToList();
        var errors = built.Diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        Assert.True(reported.Count == 4, string.Join(" | ", errors.Select(d => d.ToString())));
        foreach (var (tool, argument) in new[]
                 { ("t.text", "TenantArg 'tenantId'"), ("t.optional", "TenantArg 'tenantId'"),
                   ("t.scopetext", "ScopeArg 'scopeId'"), ("t.scopeoptional", "ScopeArg 'scopeId'") })
            Assert.Contains(reported, m => m.Contains("\"" + tool + "\"", StringComparison.Ordinal)
                && m.Contains(argument + " must be a required Guid", StringComparison.Ordinal));
    }
}
