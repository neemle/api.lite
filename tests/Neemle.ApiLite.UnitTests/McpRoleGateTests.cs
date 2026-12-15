using System.Globalization;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27 (§803 F03), over the declared form (APIL-198): the gates REST asks of the models' services (a tenant owner, a
// tenant member, an owner or a permission holder, a scope mutator, declared with [assembly: ApiLiteGate]) are asked on
// MCP too, in the same position: instead of the model's Reach question, after the arguments are read and before the
// admission stage.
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
        AssertRefused(CallOn(DeclaredFixture, "role.owner", Tenant_, User.ToString()));
        Assert.Equal([$"TenantOwner|{Tenant}"], Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] [RequireTenantOwner]: the owner runs the action, and a tenant "
        + "with no owner is refused")]
    public void The_owner_passes()
    {
        Reset();
        Owner = User;
        Assert.False(CallOn(DeclaredFixture, "role.owner", Tenant_, User.ToString()).IsError);
        Assert.Equal(1, McpSecurityFixtures.Ran);

        Reset();
        AssertRefused(CallOn(DeclaredFixture, "role.owner", Tenant_, User.ToString()));
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] [RequireTenantMember]: a non-member is refused and the action "
        + "does not run; a member runs")]
    public void Membership_is_asked()
    {
        Reset();
        AssertRefused(CallOn(DeclaredFixture, "role.member", Tenant_, User.ToString()));
        Assert.Equal([$"IsTenantMember|{User}|{Tenant}"], Access);

        Reset();
        Member = true;
        Assert.False(CallOn(DeclaredFixture, "role.member", Tenant_, User.ToString()).IsError);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] [RequireTenantOwnerOrPermission]: neither owner nor permission "
        + "holder is refused; either passes")]
    public void Owner_or_permission_is_asked()
    {
        Reset();
        AssertRefused(CallOn(DeclaredFixture, "role.either", Tenant_, User.ToString()));
        Assert.Equal([$"TenantOwner|{Tenant}", $"HasPermission|{User}|{Tenant}|items.either"], Access);

        Reset();
        HoldsPermission = true;
        Assert.False(CallOn(DeclaredFixture, "role.either", Tenant_, User.ToString()).IsError);

        Reset();
        Owner = User;
        Assert.False(CallOn(DeclaredFixture, "role.either", Tenant_, User.ToString()).IsError);
        Assert.Equal([$"TenantOwner|{Tenant}"], Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] [RequireScopeMutate]: a caller who may not mutate the scope is "
        + "refused and the action does not run; one who may runs")]
    public void Scope_mutation_is_asked()
    {
        var arguments = $$"""{"scopeId":"{{Scope}}"}""";
        Reset();
        AssertRefused(CallOn(DeclaredFixture, "role.mutate", arguments, User.ToString()));
        Assert.Equal([$"CanMutateScope|{User}|{Scope}"], Access);

        Reset();
        CanMutate = true;
        ScopeTenant = Tenant;
        Assert.False(CallOn(DeclaredFixture, "role.mutate", arguments, User.ToString()).IsError);
        Assert.Equal(1, McpSecurityFixtures.Ran);
        Assert.Equal([$"CanMutateScope|{User}|{Scope}", $"ScopeTenantId|{Scope}"], Access);

        // APIL-198: a scope whose tenant the service does not answer is refused (Legacy admitted it).
        Reset();
        CanMutate = true;
        AssertRefused(CallOn(DeclaredFixture, "role.mutate", arguments, User.ToString()));
        Assert.Equal([$"CanMutateScope|{User}|{Scope}", $"ScopeTenantId|{Scope}"], Access);
        Assert.Equal(["access", "access"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] the gate sits before the stage; a refusing gate stops the call there")]
    public void The_role_gate_is_between_the_arguments_and_the_stage()
    {
        Reset();
        Owner = User;
        CallOn(DeclaredFixture, "role.owner", Tenant_, User.ToString());
        Assert.Equal(["access", "stage", "action"], Order);

        // APIL-198: the Legacy block of a host admission that refused with its own text is the removed mechanism; its
        // subject, a first gate that refuses before the stage, is this refusal by the gate itself, masked.
        Reset();
        var refused = CallOn(DeclaredFixture, "role.owner", Tenant_, User.ToString());
        AssertRefused(refused);
        Assert.Equal(["access"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] an anonymous caller is refused 'Unauthorized' before the role "
        + "gate is asked")]
    public void Authentication_precedes_the_role_gate()
    {
        Reset();
        var answer = CallOn(DeclaredFixture, "role.owner", Tenant_, null);

        Assert.Equal("Unauthorized", answer.Text);
        Assert.Empty(Order);
        Assert.Empty(Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03][APIL-199] MCP pin: a declared gate attribute on a tool that "
        + "authenticates nobody is refused at build time, APILITE063, and the tool gets no wrapper")]
    public void A_role_attribute_alone_is_refused()
    {
        var built = Compile(DeclaredVariant("""
            public class RoleWithoutAuthorize
            {
                [SecOwner]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("role.noauth", Description = "no authenticate", Mask = "Masked answer",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> NoAuth(Guid tenantId) => Act.Run();
            }
            """));

        var refused = Assert.Single(built.Diagnostics, d => d.Id == "APILITE063");
        Assert.Equal(DiagnosticSeverity.Error, refused.Severity);
        Assert.Contains("[SecOwner]", refused.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.DoesNotContain(McpToolGenerator.MethodName("role.noauth") + "(", built.Tools, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03][APIL-198] REST pin: a declared gate attribute on an action that "
        + "authenticates nobody is refused at build time, APILITE040 (Legacy: the endpoint mapped with no gate)")]
    public void REST_refuses_a_gate_attribute_without_authorize()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "RolePin" + Guid.NewGuid().ToString("N"),
                [GeneratorCompileHarness.Parse("""
                    using System;
                    using System.Threading.Tasks;
                    using Microsoft.AspNetCore.Http;
                    using Neemle.ApiLite;
                    using Neemle.ApiLite.Declarations;
                    [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(RolePin.Service), Reach = "Reach")]
                    [assembly: ApiLiteGate(typeof(RolePin.OwnerAttribute), Model = "tenantId", Method = "TenantOwner")]
                    namespace RolePin;
                    public sealed class OwnerAttribute : Attribute { }
                    public sealed class Service
                    {
                        public Task<bool> Reach(Guid caller, Guid id) => Task.FromResult(true);
                        public Task<bool> TenantOwner(Guid caller, Guid id) => Task.FromResult(true);
                    }
                    [ApiController("tenants/{tenantId}")]
                    public class C
                    {
                        [Get("x")]
                        [Owner]
                        public Task<IResult> X(Guid tenantId) => Task.FromResult(Results.Ok());
                    }
                    """)],
                GeneratorCompileHarness.PlatformReferences(), nullable: false),
            new Generator.ApiGenerator());

        var reported = Assert.Single(run.Diagnostics, d => d.Id == "APILITE040");
        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, reported.Severity);
        Assert.Contains("Action 'X'", reported.GetMessage(), StringComparison.Ordinal);
    }

    private const string Reason =
        "the gate of model '{0}' has no id to ask about: the tool declares no required argument of that model, typed as "
        + "the host declared it";

    [Fact(DisplayName = "[SEC][APIL-27][F03] a gate on a tool that names no required id of its model is APILITE035, "
        + "naming the tool and the model")]
    public void A_role_gate_without_a_tenant_is_reported()
    {
        var built = Compile(DeclaredVariant("""
            [Authorize]
            public class T
            {
                [SecMember]
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("t.member", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Member() => Act.Run();

                [SecScopeMutate]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("t.mutate", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Mutate(Guid tenantId) => Act.Run();
            }
            """));

        var reported = built.Diagnostics.Where(d => d.Id == "APILITE035").Select(d => d.GetMessage()).Order().ToArray();
        Assert.Equal(
            [
                "Sec.T.Member ([McpTool(\"t.member\")]): " + string.Format(Reason, "tenantId"),
                "Sec.T.Mutate ([McpTool(\"t.mutate\")]): " + string.Format(Reason, "scopeId"),
            ],
            reported);
        Assert.DoesNotContain("t.member", built.Tools, StringComparison.Ordinal);
        Assert.DoesNotContain("t.mutate", built.Tools, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27][QA-R1] a gate on a tenant or scope argument that is a text, or an optional "
        + "id, is APILITE035: the gate asks about a required id typed as the host declared it")]
    public void A_role_gate_on_a_loose_id_argument_is_reported()
    {
        var built = Compile(DeclaredVariant("""
            [Authorize]
            public class T
            {
                [SecMember]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("t.text", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Text(string tenantId) => Act.Run();

                [SecOwner]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId", AbsentReason = "fixture")]
                [McpTool("t.optional", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Optional(Guid? tenantId = null) => Act.Run();

                [SecScopeMutate]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("t.scopetext", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> ScopeText(string scopeId) => Act.Run();

                [SecScopeMutate]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId", AbsentReason = "fixture")]
                [McpTool("t.scopeoptional", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> ScopeOptional(Guid? scopeId = null) => Act.Run();
            }
            """));

        var reported = built.Diagnostics.Where(d => d.Id == "APILITE035").Select(d => d.GetMessage()).Order().ToArray();
        string Loose(string method, string tool, string model) =>
            $"Sec.T.{method} ([McpTool(\"{tool}\")]): argument '{model}' of model '{model}' must be a required "
            + "argument typed as the host declared it (System.Guid)";
        Assert.Equal(
            new[]
            {
                Loose("Optional", "t.optional", "tenantId"), Loose("ScopeOptional", "t.scopeoptional", "scopeId"),
                Loose("ScopeText", "t.scopetext", "scopeId"), Loose("Text", "t.text", "tenantId"),
            }.Order(StringComparer.Ordinal),
            reported.Order(StringComparer.Ordinal));
    }
}
