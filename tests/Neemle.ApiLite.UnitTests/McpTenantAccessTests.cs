using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27 (§803 round 2): an authenticated MCP tool is asked what the REST endpoint is asked. A tenant argument asks
// ITenantAccess.CanAccessTenant (unless a tenant-role attribute replaces it), a scope argument asks CanAccessScope
// (unless [RequireScopeMutate] replaces it), every declared tenant and scope is asked, an empty id is refused, and the
// same question is not asked twice.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpTenantAccessTests
{
    private static readonly Guid User = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantA = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TenantB = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid ScopeA = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly Guid ScopeB = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly Guid Item = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private static string Tenant(Guid id) => $$"""{"tenantId":"{{id}}"}""";

    private static string Scope(Guid id) => $$"""{"scopeId":"{{id}}"}""";

    private static void AssertRefused(Answer answer)
    {
        Assert.True(answer.IsError, answer.Wire);
        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal("forbidden", answer.Kind);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F04] a tool with a tenant argument and no role attribute asks "
        + "CanAccessTenant, and the answer decides: refused when false, runs when true")]
    public void The_tenant_is_asked_and_its_answer_decides()
    {
        Reset();
        CanTenant = false;
        AssertRefused(Call("access.tenant", Tenant(TenantA), User.ToString()));
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);

        Reset();
        var granted = Call("access.tenant", Tenant(TenantA), User.ToString());
        Assert.False(granted.IsError, granted.Wire);
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F04] a tool with a scope argument and no [RequireScopeMutate] asks "
        + "CanAccessScope, and the answer decides")]
    public void The_scope_is_asked_and_its_answer_decides()
    {
        Reset();
        CanScope = false;
        AssertRefused(Call("access.scope", Scope(ScopeA), User.ToString()));
        Assert.Equal([$"CanAccessScope|{User}|{ScopeA}"], Access);

        Reset();
        Assert.False(Call("access.scope", Scope(ScopeA), User.ToString()).IsError);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F04] a role attribute replaces the default question, as on REST: the "
        + "default one is not asked beside it")]
    public void A_role_attribute_replaces_the_default()
    {
        Reset();
        Member = true;
        CanTenant = false;
        Assert.False(Call("role.member", Tenant(TenantA), User.ToString()).IsError);
        Assert.Equal([$"IsTenantMember|{User}|{TenantA}"], Access);

        Reset();
        CanMutate = true;
        CanScope = false;
        Assert.False(Call("role.mutate", Scope(ScopeA), User.ToString()).IsError);
        Assert.Equal([$"CanMutateScope|{User}|{ScopeA}", $"ScopeTenantId|{ScopeA}"], Access);

        Reset();
        AssertRefused(Call("role.member", Tenant(TenantA), User.ToString()));
        Reset();
        AssertRefused(Call("role.mutate", Scope(ScopeA), User.ToString()));
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F04] the default question sits after the tenancy admission and before "
        + "the stage; a refusing admission answers first")]
    public void The_default_question_has_the_rest_position()
    {
        Reset();
        Call("access.tenant", Tenant(TenantA), User.ToString());
        Assert.Equal(["tenancy", "access", "stage", "action"], Order);

        Reset();
        TenancyRefusal = "tenant not admitted";
        Call("access.tenant", Tenant(TenantA), User.ToString());
        Assert.Equal(["tenancy"], Order);

        Reset();
        CanTenant = false;
        AssertRefused(Call("access.tenant", Tenant(TenantA), User.ToString()));
        Assert.Equal(["tenancy", "access"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F04] a public tool, an anonymous call and an absent optional tenant ask "
        + "nothing of ITenantAccess")]
    public void Nothing_is_asked_when_nothing_is_private_or_given()
    {
        Reset();
        CanTenant = false;
        CanScope = false;
        var open = Call("access.public", $$"""{"tenantId":"{{TenantA}}","scopeId":"{{ScopeA}}"}""", null);
        Assert.False(open.IsError, open.Wire);

        var anonymous = Call("access.tenant", Tenant(TenantA), null);
        Assert.Equal("Unauthorized", anonymous.Text);

        CanTenant = true;
        var absent = Call("access.optional", "{}", User.ToString());
        Assert.False(absent.IsError, absent.Wire);
        Assert.Empty(Access);

        Reset();
        CanTenant = false;
        AssertRefused(Call("access.optional", Tenant(TenantA), User.ToString()));
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F01] every declared tenant argument is asked and all must pass")]
    public void Every_tenant_is_asked()
    {
        var arguments = $$"""{"tenantA":"{{TenantA}}","tenantB":"{{TenantB}}"}""";
        Reset();
        Assert.False(Call("access.two", arguments, User.ToString()).IsError);
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}", $"CanAccessTenant|{User}|{TenantB}"], Access);

        Reset();
        CanTenant = false;
        AssertRefused(Call("access.two", arguments, User.ToString()));
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F01][R2-F02] a permission on a tool with two scopes is asked about each "
        + "scope's tenant, and a refusal on the second refuses the call")]
    public void Every_scope_tenant_is_asked()
    {
        var arguments = $$"""{"scopeA":"{{ScopeA}}","scopeB":"{{ScopeB}}"}""";
        Reset();
        ScopeTenants[ScopeA] = TenantA;
        ScopeTenants[ScopeB] = TenantB;
        Assert.False(Call("access.scopes", arguments, User.ToString()).IsError);
        Assert.Equal([$"{User}|items.write|{TenantA}", $"{User}|items.write|{TenantB}"], Asked);

        Reset();
        ScopeTenants[ScopeA] = TenantA;
        ScopeTenants[ScopeB] = TenantB;
        Decide = (_, _, tenant) => tenant == TenantA;
        AssertRefused(Call("access.scopes", arguments, User.ToString()));
        Assert.Equal([$"{User}|items.write|{TenantA}", $"{User}|items.write|{TenantB}"], Asked);
        Assert.Equal(["tenancy", "tenancy", "access", "access", "access", "access", "stage", "stage", "permission",
            "permission"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F01] a scope's tenant and a tenant argument are both asked: the "
        + "scope's tenant does not stand in for the argument")]
    public void The_scope_tenant_and_the_tenant_argument_are_both_asked()
    {
        var arguments = $$"""{"tenantId":"{{TenantB}}","scopeId":"{{ScopeA}}"}""";
        Reset();
        ScopeTenant = TenantA;
        Assert.False(Call("scope.both", arguments, User.ToString()).IsError);
        Assert.Equal([$"{User}|items.write|{TenantA}", $"{User}|items.write|{TenantB}"], Asked);

        Reset();
        ScopeTenant = TenantA;
        Decide = (_, _, tenant) => tenant == TenantA;
        AssertRefused(Call("scope.both", arguments, User.ToString()));
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F21] the same tenant is asked once, however many arguments name it")]
    public void An_equal_tenant_is_asked_once()
    {
        var arguments = $$"""{"tenantA":"{{TenantA}}","tenantB":"{{TenantA}}"}""";
        Reset();
        var answer = Call("access.same", arguments, User.ToString());

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(1, McpSecurityFixtures.Ran);
        Assert.Equal([$"{User}|items.write|{TenantA}"], Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F03][R2-F09] an empty tenant or scope id is refused before any role or "
        + "permission question is asked")]
    public void An_empty_id_is_refused_unasked()
    {
        foreach (var (tool, arguments) in new[]
        {
            ("access.tenant", Tenant(Guid.Empty)), ("access.scope", Scope(Guid.Empty)),
            ("role.owner", Tenant(Guid.Empty)), ("role.member", Tenant(Guid.Empty)),
            ("role.either", Tenant(Guid.Empty)), ("role.mutate", Scope(Guid.Empty)),
            ("tenant.perm", Tenant(Guid.Empty)),
        })
        {
            Reset();
            AssertRefused(Call(tool, arguments, User.ToString()));
            Assert.Empty(Access);
            Assert.Empty(Asked);
        }
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F03] a scope whose tenant is the empty id is refused and the authorizer "
        + "is not asked")]
    public void An_empty_scope_tenant_is_refused()
    {
        Reset();
        ScopeTenant = Guid.Empty;
        AssertRefused(Call("scope.perm", Scope(ScopeA), User.ToString()));

        Assert.Empty(Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F12] role gate, stage and permission in one call: each refuses in its "
        + "own position and the later ones are not reached")]
    public void The_gates_refuse_in_order()
    {
        var arguments = Tenant(TenantA);
        Reset();
        Member = true;
        Assert.False(Call("order.all", arguments, User.ToString()).IsError);
        Assert.Equal(["tenancy", "access", "stage", "permission", "action"], Order);

        Reset();
        AssertRefused(Call("order.all", arguments, User.ToString()));
        Assert.Equal(["tenancy", "access"], Order);

        Reset();
        Member = true;
        StageAnswer = _ => false;
        Call("order.all", arguments, User.ToString());
        Assert.Equal(["tenancy", "access", "stage"], Order);

        Reset();
        Member = true;
        Decide = (_, _, _) => false;
        AssertRefused(Call("order.all", arguments, User.ToString()));
        Assert.Equal(["tenancy", "access", "stage", "permission"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F20] the denial row names the tenant that was refused: a scope's tenant "
        + "and a tenant argument, either one")]
    public void The_denial_row_names_the_refused_tenant()
    {
        var arguments = $$"""{"tenantId":"{{TenantB}}","scopeId":"{{ScopeA}}","itemId":"{{Item}}"}""";
        Reset();
        ScopeTenant = TenantA;
        Decide = (_, _, tenant) => tenant != TenantA;
        AssertRefused(Call("scope.audit", arguments, User.ToString()));
        Assert.Equal(new PermissionDenialAudit(User, TenantA, null, "item", Item, "write"), Assert.Single(Denials));

        Reset();
        ScopeTenant = TenantA;
        Decide = (_, _, tenant) => tenant != TenantB;
        AssertRefused(Call("scope.audit", arguments, User.ToString()));
        Assert.Equal(new PermissionDenialAudit(User, TenantB, null, "item", Item, "write"), Assert.Single(Denials));

        Reset();
        ScopeTenant = TenantA;
        Assert.False(Call("scope.audit", arguments, User.ToString()).IsError);
        Assert.Empty(Denials);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R3-F01][R3-F11][R4-F04][R4-F05] a bad id anywhere in the list (text that "
        + "is no id, the empty id of a tenant, of a scope, in either order, with and without a denial audit) refuses "
        + "the call before the first question is asked, and files no audit row")]
    public void A_later_bad_id_is_refused_before_any_question()
    {
        var bad = new (string Tool, string Arguments)[]
        {
            ("access.text", $$"""{"tenantA":"{{TenantA}}","tenantB":"not-a-guid"}"""),
            ("access.text", $$"""{"tenantA":"{{TenantA}}","tenantB":"{{Guid.Empty}}"}"""),
            ("access.two", $$"""{"tenantA":"{{TenantA}}","tenantB":"{{Guid.Empty}}"}"""),
            ("access.scopes", $$"""{"scopeA":"{{ScopeA}}","scopeB":"{{Guid.Empty}}"}"""),
            ("scope.both", $$"""{"tenantId":"{{TenantA}}","scopeId":"{{Guid.Empty}}"}"""),
            ("scope.both", $$"""{"tenantId":"{{Guid.Empty}}","scopeId":"{{ScopeA}}"}"""),
            ("scope.audit", $$"""{"tenantId":"{{TenantA}}","scopeId":"{{Guid.Empty}}","itemId":"{{Item}}"}"""),
            ("scope.audit", $$"""{"tenantId":"{{Guid.Empty}}","scopeId":"{{ScopeA}}","itemId":"{{Item}}"}"""),
        };
        foreach (var (tool, arguments) in bad)
        {
            Reset();
            ScopeTenants[ScopeA] = TenantA;
            Decide = (_, _, _) => false;
            AssertRefused(Call(tool, arguments, User.ToString()));
            Assert.Empty(Access);
            Assert.Empty(Asked);
            Assert.Empty(Denials);
            Assert.All(Order, x => Assert.Equal("tenancy", x));
        }

        Reset();
        var valid = Call("access.text", $$"""{"tenantA":"{{TenantA}}","tenantB":"{{TenantB}}"}""", User.ToString());
        Assert.False(valid.IsError, valid.Wire);
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}", $"CanAccessTenant|{User}|{TenantB}"], Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R3-F08] denying only the second tenant refuses the call, after both were "
        + "asked, and the action does not run")]
    public void The_second_tenant_denial_refuses()
    {
        var arguments = $$"""{"tenantA":"{{TenantA}}","tenantB":"{{TenantB}}"}""";
        Reset();
        DeniedTenants.Add(TenantB);
        AssertRefused(Call("access.two", arguments, User.ToString()));
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}", $"CanAccessTenant|{User}|{TenantB}"], Access);

        Reset();
        DeniedTenants.Add(TenantA);
        AssertRefused(Call("access.two", arguments, User.ToString()));
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R3-F09] denying only the second scope refuses the call before the stage and "
        + "the permission are reached")]
    public void The_second_scope_denial_refuses()
    {
        var arguments = $$"""{"scopeA":"{{ScopeA}}","scopeB":"{{ScopeB}}"}""";
        Reset();
        ScopeTenants[ScopeA] = TenantA;
        ScopeTenants[ScopeB] = TenantB;
        DeniedScopes.Add(ScopeB);
        AssertRefused(Call("access.scopes", arguments, User.ToString()));

        Assert.Equal([$"CanAccessScope|{User}|{ScopeA}", $"CanAccessScope|{User}|{ScopeB}"], Access);
        Assert.Empty(Asked);
        Assert.DoesNotContain("stage", Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R3-F10] a tool with a tenant and a scope asks both: refusing only the scope, "
        + "or only the tenant, refuses; both held runs")]
    public void The_tenant_and_the_scope_are_both_asked()
    {
        var arguments = $$"""{"tenantId":"{{TenantB}}","scopeId":"{{ScopeA}}"}""";
        Reset();
        DeniedScopes.Add(ScopeA);
        AssertRefused(Call("scope.both", arguments, User.ToString()));
        Assert.Equal([$"CanAccessTenant|{User}|{TenantB}", $"CanAccessScope|{User}|{ScopeA}"], Access);
        Assert.Empty(Asked);

        Reset();
        DeniedTenants.Add(TenantB);
        AssertRefused(Call("scope.both", arguments, User.ToString()));
        Assert.Equal([$"CanAccessTenant|{User}|{TenantB}"], Access);

        Reset();
        ScopeTenant = TenantA;
        Assert.False(Call("scope.both", arguments, User.ToString()).IsError);
        Assert.Equal(
            [$"CanAccessTenant|{User}|{TenantB}", $"CanAccessScope|{User}|{ScopeA}", $"ScopeTenantId|{ScopeA}"],
            Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R3-F12] the scope's tenant and a tenant argument that name the same tenant "
        + "are asked once")]
    public void A_scope_tenant_equal_to_the_argument_is_asked_once()
    {
        Reset();
        ScopeTenant = TenantB;
        var answer = Call("scope.both", $$"""{"tenantId":"{{TenantB}}","scopeId":"{{ScopeA}}"}""", User.ToString());

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(1, McpSecurityFixtures.Ran);
        Assert.Equal([$"{User}|items.write|{TenantB}"], Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R3-F07] a permission whose argument is null is asked as the empty permission "
        + "and an authorizer that refuses it refuses the call; an anonymous call is refused first")]
    public void A_null_permission_is_asked_as_empty()
    {
        Reset();
        Decide = (_, permission, _) => permission.Length > 0;
        AssertRefused(Call("perm.null", "{}", User.ToString()));
        Assert.Equal([$"{User}||"], Asked);

        Reset();
        Assert.Equal("Unauthorized", Call("perm.null", "{}", null).Text);
        Assert.Empty(Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R3-F13][R4-F01][R4-F09] generated text: a controller that skips tenant "
        + "resolution has no default question in its wrapper (a permission on it is still asked, for the scope's "
        + "tenant), a sibling that does not has it")]
    public void SkipTenantResolution_has_no_default_question_in_the_generated_text()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecSkip" + Guid.NewGuid().ToString("N"), Variant("""
                [Authorize]
                [ApiController("a", SkipTenantResolution = true)]
                public class Skipping
                {
                    [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                    [McpTool("t.skip", Description = "d", Mask = "m",
                        View = typeof(ThingView), Serialized = typeof(SecJson))]
                    public Task<Outcome<Thing>> Skip(Guid tenantId) => Act.Run();
                }

                [Authorize]
                [ApiController("c", SkipTenantResolution = true)]
                public class SkippingScoped
                {
                    [RequirePermission("items.write")]
                    [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId")]
                    [McpTool("t.skipscope", Description = "d", Mask = "m",
                        View = typeof(ThingView), Serialized = typeof(SecJson))]
                    public Task<Outcome<Thing>> SkipScope(Guid scopeId) => Act.Run();
                }

                [Authorize]
                [ApiController("b")]
                public class Resolving
                {
                    [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                    [McpTool("t.res", Description = "d", Mask = "m",
                        View = typeof(ThingView), Serialized = typeof(SecJson))]
                    public Task<Outcome<Thing>> Res(Guid tenantId) => Act.Run();
                }
                """),
                GeneratorCompileHarness.PlatformReferencesWith(
                    new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                        .Select(f => Path.Combine(AppContext.BaseDirectory, f))),
                uniqueName: false),
            new Generator.McpToolGenerator(), new Generator.RegistrationGenerator(), new Generator.ApiGenerator());
        var tools = run.Text("ApiLite.McpTools.g.cs");

        Assert.DoesNotContain("CanAccessTenant", McpSecurityHarness.Wrapper(tools, "TSkipTool"),
            StringComparison.Ordinal);
        Assert.Contains("CanAccessTenant", McpSecurityHarness.Wrapper(tools, "TResTool"),
            StringComparison.Ordinal);

        // R4-F01: skipping removes the access question, not the permission: the scope's tenant is still read and asked.
        var scoped = McpSecurityHarness.Wrapper(tools, "TSkipscopeTool");
        Assert.DoesNotContain("CanAccessScope", scoped, StringComparison.Ordinal);
        Assert.Contains("ScopeTenantId", scoped, StringComparison.Ordinal);
        Assert.Contains("AskAsync", scoped, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27][QA-R1] generated text: a controller that skips tenant resolution and a tool "
        + "with a permission and a tenant argument reads the tenant and asks the permission about it, with no "
        + "default question")]
    public void SkipTenantResolution_with_a_permission_still_reads_and_asks_the_tenant_argument()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecSkipPerm" + Guid.NewGuid().ToString("N"), Variant("""
                [Authorize]
                [ApiController("a", SkipTenantResolution = true)]
                public class SkippingPermitted
                {
                    [RequirePermission("items.write")]
                    [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                    [McpTool("t.skipperm", Description = "d", Mask = "m",
                        View = typeof(ThingView), Serialized = typeof(SecJson))]
                    public Task<Outcome<Thing>> SkipPerm(Guid tenantId) => Act.Run();
                }
                """),
                GeneratorCompileHarness.PlatformReferencesWith(
                    new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                        .Select(f => Path.Combine(AppContext.BaseDirectory, f))),
                uniqueName: false),
            new Generator.McpToolGenerator(), new Generator.RegistrationGenerator(), new Generator.ApiGenerator());
        var wrapper = McpSecurityHarness.Wrapper(run.Text("ApiLite.McpTools.g.cs"), "TSkippermTool");

        Assert.DoesNotContain("CanAccessTenant", wrapper, StringComparison.Ordinal);
        Assert.Contains("TryTenantOf", wrapper, StringComparison.Ordinal);
        Assert.Contains("AskAsync", wrapper, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R4-F06] a scope whose tenant is the empty id, among several scopes, refuses "
        + "the call and the authorizer is not asked even about the scopes with a real tenant")]
    public void A_derived_empty_tenant_among_several_scopes_refuses_unasked()
    {
        var arguments = $$"""{"scopeA":"{{ScopeA}}","scopeB":"{{ScopeB}}"}""";
        foreach (var (first, second) in new (Guid, Guid)[] { (TenantA, Guid.Empty), (Guid.Empty, TenantA) })
        {
            Reset();
            ScopeTenants[ScopeA] = first;
            ScopeTenants[ScopeB] = second;
            AssertRefused(Call("access.scopes", arguments, User.ToString()));
            Assert.Empty(Asked);
            Assert.DoesNotContain("permission", Order);
        }

        Reset();
        ScopeTenants[ScopeA] = TenantA;
        ScopeTenants[ScopeB] = TenantB;
        Assert.False(Call("access.scopes", arguments, User.ToString()).IsError);
    }
}
