using System.Text.RegularExpressions;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-192: the declared form of the MCP security helpers. The fixture is the one of Standard written over declared
// models (tenantId, and scopeId under it), called through CallOn; the Legacy fixture and Call are what they were. These
// rows prove the declared form emits the model gates, the two forms are independent compilations in one process, and
// what a row that migrates from Legacy to declared can keep or must change (the parity table, one entry per question).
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

    private static string ToolNames(string source) =>
        string.Join(",", Regex.Matches(source, "McpTool\\(\"([^\"]+)\"").Select(m => m.Groups[1].Value).Order());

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
        Assert.Contains("AdmitTenancy(", Fixture.Tools, StringComparison.Ordinal);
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

    [Fact(DisplayName = "the declared fixture holds every tool of Standard under the same name, and its variant "
        + "compiles over the declared head")]
    public void The_declared_fixture_has_every_standard_tool()
    {
        Assert.Equal(ToolNames(Standard), ToolNames(DeclaredStandard));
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

    [Fact(DisplayName = "the Legacy fixture and the declared one are independent compilations: the Legacy answers are "
        + "the same before and after the declared one loaded, and the host admission is only in the Legacy one")]
    public void The_two_forms_are_independent()
    {
        Reset();
        var toolsBefore = Fixture.Tools;
        var before = Call("access.tenant", Tenant(TenantA), User.ToString());
        var orderBefore = Order.ToArray();
        var accessBefore = Access.ToArray();

        Reset();
        var declared = CallOn(DeclaredFixture, "access.tenant", Tenant(TenantA), User.ToString());
        var declaredOrder = Order.ToArray();

        Reset();
        var after = Call("access.tenant", Tenant(TenantA), User.ToString());

        Assert.NotSame(Fixture.Assembly, DeclaredFixture.Assembly);
        Assert.Same(toolsBefore, Fixture.Tools);
        Assert.Equal(before, after);
        Assert.Equal(orderBefore, Order.ToArray());
        Assert.Equal(accessBefore, Access.ToArray());
        Assert.Contains("tenancy", orderBefore);
        Assert.DoesNotContain("tenancy", declaredOrder);
        Assert.Equal(before.IsError, declared.IsError);
    }

    [Fact(DisplayName = "CallOn on the Legacy fixture answers what Call answers")]
    public void CallOn_serves_a_legacy_built_as_Call_does()
    {
        Reset();
        var viaCall = Call("access.tenant", Tenant(TenantA), User.ToString());
        var order = Order.ToArray();

        Reset();
        var viaCallOn = CallOn(Fixture, "access.tenant", Tenant(TenantA), User.ToString());

        Assert.Equal(viaCall, viaCallOn);
        Assert.Equal(order, Order.ToArray());
    }

    private sealed record Case(string Name, string Tool, string Arguments, Action? State = null);

    private static string Snapshot(Answer answer) =>
        $"error={answer.IsError} text={answer.Text} kind={answer.Kind} ran={McpSecurityFixtures.Ran} "
        + $"access=[{string.Join(";", Access)}] asked=[{string.Join(";", Asked)}] "
        + $"order=[{string.Join(";", Order.Where(o => o != "tenancy"))}] "
        + $"denials=[{string.Join(";", Denials)}]";

    private static string Both(string tool, string arguments, Action? state, bool declared)
    {
        Reset();
        state?.Invoke();
        var answer = declared
            ? CallOn(DeclaredFixture, tool, arguments, User.ToString())
            : Call(tool, arguments, User.ToString());
        return Snapshot(answer);
    }

    [Fact(DisplayName = "a row that migrates from Legacy to declared keeps its questions: the model, role, permission "
        + "and audit questions, their words, their answers and the audit row are the same in both forms")]
    public void The_questions_are_the_same_in_both_forms()
    {
        var two = $$"""{"tenantA":"{{TenantA}}","tenantB":"{{TenantB}}"}""";
        var scope = $$"""{"scopeId":"{{ScopeA}}"}""";
        var audited = $$"""{"tenantId":"{{TenantA}}","itemId":"{{Item}}"}""";
        Case[] cases =
        [
            new("tenant granted", "access.tenant", Tenant(TenantA)),
            new("tenant refused", "access.tenant", Tenant(TenantA), () => CanTenant = false),
            new("tenant of a list refused", "access.tenant", Tenant(TenantA), () => DeniedTenants.Add(TenantA)),
            new("scope granted", "access.scope", scope, () => ScopeTenant = TenantA),
            new("scope refused", "access.scope", scope, () => CanScope = false),
            new("owner", "role.owner", Tenant(TenantA), () => Owner = User),
            new("not owner", "role.owner", Tenant(TenantA)),
            new("another owner", "role.owner", Tenant(TenantA), () => Owner = TenantB),
            new("member", "role.member", Tenant(TenantA), () => Member = true),
            new("not member", "role.member", Tenant(TenantA)),
            new("owner or permission, permission", "role.either", Tenant(TenantA), () => HoldsPermission = true),
            new("owner or permission, owner", "role.either", Tenant(TenantA), () => Owner = User),
            new("owner or permission, neither", "role.either", Tenant(TenantA)),
            new("mutate", "role.mutate", scope, () => { CanMutate = true; ScopeTenant = TenantA; }),
            new("not mutate", "role.mutate", scope),
            new("permission granted", "tenant.perm", Tenant(TenantA)),
            new("permission refused", "tenant.perm", Tenant(TenantA), () => Decide = (_, _, _) => false),
            new("denial row of a tenant", "tenant.denied", audited, () => Decide = (_, _, _) => false),
            new("denial row without an entity", "tenant.noentity", Tenant(TenantA), () => Decide = (_, _, _) => false),
            new("two tenants", "access.two", two),
            new("two tenants, the second refused", "access.two", two, () => DeniedTenants.Add(TenantB)),
            new("optional tenant absent", "access.optional", "{}"),
            new("optional tenant present", "access.optional", Tenant(TenantA)),
            new("order of the gates", "order.all", Tenant(TenantA), () => Member = true),
            new("order of the gates, role refused", "order.all", Tenant(TenantA)),
            new("optional tenant with a permission, absent", "tenant.optional", "{}"),
            new("permission without a model", "mixed.perm", "{}"),
            new("permission without a model, refused", "mixed.perm", "{}", () => Decide = (_, _, _) => false),
            new("a tenant that is no id", "access.text", $$"""{"tenantA":"{{TenantA}}","tenantB":"not-a-guid"}"""),
            new("tenant and scope with a permission", "scope.both",
                $$"""{"tenantId":"{{TenantA}}","scopeId":"{{ScopeA}}"}""", () => ScopeTenant = TenantA),
            new("scope with a permission", "scope.perm", scope, () => ScopeTenant = TenantA),
            new("no tenant on a public tool", "access.public",
                $$"""{"tenantId":"{{TenantA}}","scopeId":"{{ScopeA}}"}""", () => ScopeTenant = TenantA),
        ];

        var differing = cases
            .Select(c => (c.Name, Legacy: Both(c.Tool, c.Arguments, c.State, false),
                Declared: Both(c.Tool, c.Arguments, c.State, true)))
            .Where(r => r.Legacy != r.Declared)
            .Select(r => $"{r.Name}\n  Legacy   {r.Legacy}\n  declared {r.Declared}")
            .ToArray();

        Assert.Empty(differing);
    }

    [Fact(DisplayName = "what a migrating row must change: a scope whose parent the service does not answer is refused "
        + "(Legacy admitted it), and the denial row of a refused scope root names the scope")]
    public void The_differences_of_the_declared_form_are_these()
    {
        var scope = $$"""{"scopeId":"{{ScopeA}}"}""";
        Reset();
        var unparented = CallOn(DeclaredFixture, "access.scope", scope, User.ToString());
        Assert.True(unparented.IsError, unparented.Wire);
        Assert.Equal([$"CanAccessScope|{User}|{ScopeA}", $"ScopeTenantId|{ScopeA}"], Access);
        Assert.Equal(0, McpSecurityFixtures.Ran);
        Reset();
        Assert.False(Call("access.scope", scope, User.ToString()).IsError);

        var arguments = $$"""{"tenantId":"{{TenantB}}","scopeId":"{{ScopeA}}","itemId":"{{Item}}"}""";
        Reset();
        ScopeTenant = TenantA;
        Decide = (_, _, tenant) => tenant != TenantA;
        var refused = CallOn(DeclaredFixture, "scope.audit", arguments, User.ToString());
        Assert.True(refused.IsError, refused.Wire);
        Assert.Equal(
            new PermissionDenialAudit(User, TenantA, ScopeA, "item", Item, "write"), Assert.Single(Denials));
        Reset();
        ScopeTenant = TenantA;
        Decide = (_, _, tenant) => tenant != TenantA;
        Call("scope.audit", arguments, User.ToString());
        Assert.Equal(new PermissionDenialAudit(User, TenantA, null, "item", Item, "write"), Assert.Single(Denials));
    }
}
