using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27 (§803 round 2), over the declared form (APIL-198): an authenticated MCP tool is asked what the REST endpoint is
// asked. A tenant argument asks the tenant model's Reach (CanAccessTenant, unless a host gate replaces it), a scope
// argument asks the scope model's (CanAccessScope, unless a host gate replaces it) and then reads the scope's tenant,
// every declared tenant and scope is asked in the order the declarations give, an empty id is refused, and the same
// question is not asked twice. The order of Order, Access and Asked is the declared one, asserted exactly.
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

    private static Answer Invoke(string tool, string arguments, string? caller) =>
        CallOn(DeclaredFixture, tool, arguments, caller);

    private static void AssertRefused(Answer answer)
    {
        Assert.True(answer.IsError, answer.Wire);
        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal("forbidden", answer.Kind);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    private static readonly string[] Allowed = ["access", "stage", "action"];

    [Fact(DisplayName = "[SEC][APIL-27][R2-F04] a tool with a tenant argument and no gate attribute asks "
        + "CanAccessTenant, and the answer decides: refused when false, runs when true")]
    public void The_tenant_is_asked_and_its_answer_decides()
    {
        Reset();
        CanTenant = false;
        AssertRefused(Invoke("access.tenant", Tenant(TenantA), User.ToString()));
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);
        Assert.Equal(["access"], Order);

        Reset();
        var granted = Invoke("access.tenant", Tenant(TenantA), User.ToString());
        Assert.False(granted.IsError, granted.Wire);
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);
        Assert.Equal(Allowed, Order);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F04] a tool with a scope argument and no gate attribute asks "
        + "CanAccessScope and reads the scope's tenant, and the answer decides; a scope whose tenant the service does "
        + "not answer is refused (APIL-198: Legacy admitted it)")]
    public void The_scope_is_asked_and_its_answer_decides()
    {
        Reset();
        CanScope = false;
        AssertRefused(Invoke("access.scope", Scope(ScopeA), User.ToString()));
        Assert.Equal([$"CanAccessScope|{User}|{ScopeA}"], Access);
        Assert.Equal(["access"], Order);

        Reset();
        ScopeTenant = TenantA;
        Assert.False(Invoke("access.scope", Scope(ScopeA), User.ToString()).IsError);
        Assert.Equal([$"CanAccessScope|{User}|{ScopeA}", $"ScopeTenantId|{ScopeA}"], Access);
        Assert.Equal(["access", "access", "stage", "action"], Order);
        Assert.Equal(1, McpSecurityFixtures.Ran);

        Reset();
        AssertRefused(Invoke("access.scope", Scope(ScopeA), User.ToString()));
        Assert.Equal([$"CanAccessScope|{User}|{ScopeA}", $"ScopeTenantId|{ScopeA}"], Access);
        Assert.Equal(["access", "access"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F04] a gate attribute replaces the default question, as on REST: the "
        + "default one is not asked beside it")]
    public void A_role_attribute_replaces_the_default()
    {
        Reset();
        Member = true;
        CanTenant = false;
        Assert.False(Invoke("role.member", Tenant(TenantA), User.ToString()).IsError);
        Assert.Equal([$"IsTenantMember|{User}|{TenantA}"], Access);

        Reset();
        CanMutate = true;
        CanScope = false;
        ScopeTenant = TenantA;
        Assert.False(Invoke("role.mutate", Scope(ScopeA), User.ToString()).IsError);
        Assert.Equal([$"CanMutateScope|{User}|{ScopeA}", $"ScopeTenantId|{ScopeA}"], Access);

        Reset();
        AssertRefused(Invoke("role.member", Tenant(TenantA), User.ToString()));
        Reset();
        AssertRefused(Invoke("role.mutate", Scope(ScopeA), User.ToString()));
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F04] the default question sits before the stage, and a refusing answer "
        + "stops the call there: no host admission is asked first, and nothing after the question runs")]
    public void The_default_question_has_the_rest_position()
    {
        Reset();
        Invoke("access.tenant", Tenant(TenantA), User.ToString());
        Assert.Equal(Allowed, Order);

        // APIL-198: the Legacy block of a host admission that refused with its own text ('tenant not admitted') is the
        // removed mechanism; its subject, a first gate that refuses before the stage, is this refusal by the model.
        Reset();
        CanTenant = false;
        var refused = Invoke("access.tenant", Tenant(TenantA), User.ToString());
        AssertRefused(refused);
        Assert.Equal(["access"], Order);
        Assert.Empty(Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F04] a public tool, an anonymous call and an absent optional tenant ask "
        + "nothing of the model service")]
    public void Nothing_is_asked_when_nothing_is_private_or_given()
    {
        Reset();
        CanTenant = false;
        CanScope = false;
        var open = Invoke("access.public", $$"""{"tenantId":"{{TenantA}}","scopeId":"{{ScopeA}}"}""", null);
        Assert.False(open.IsError, open.Wire);

        var anonymous = Invoke("access.tenant", Tenant(TenantA), null);
        Assert.Equal("Unauthorized", anonymous.Text);

        CanTenant = true;
        var absent = Invoke("access.optional", "{}", User.ToString());
        Assert.False(absent.IsError, absent.Wire);
        Assert.Empty(Access);
        Assert.Equal(["stage", "action", "stage", "action"], Order);

        Reset();
        CanTenant = false;
        AssertRefused(Invoke("access.optional", Tenant(TenantA), User.ToString()));
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F01] every declared tenant argument is asked and all must pass")]
    public void Every_tenant_is_asked()
    {
        var arguments = $$"""{"tenantA":"{{TenantA}}","tenantB":"{{TenantB}}"}""";
        Reset();
        Assert.False(Invoke("access.two", arguments, User.ToString()).IsError);
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}", $"CanAccessTenant|{User}|{TenantB}"], Access);
        Assert.Equal(["access", "access", "stage", "stage", "action"], Order);

        Reset();
        CanTenant = false;
        AssertRefused(Invoke("access.two", arguments, User.ToString()));
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);
        Assert.Equal(["access"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F01][R2-F02] a permission on a tool with two scopes is asked about each "
        + "scope's tenant, and a refusal on the second refuses the call; the questions are asked scope by scope")]
    public void Every_scope_tenant_is_asked()
    {
        var arguments = $$"""{"scopeA":"{{ScopeA}}","scopeB":"{{ScopeB}}"}""";
        string[] interleaved =
        [
            $"CanAccessScope|{User}|{ScopeA}", $"ScopeTenantId|{ScopeA}", $"CanAccessScope|{User}|{ScopeB}",
            $"ScopeTenantId|{ScopeB}",
        ];
        Reset();
        ScopeTenants[ScopeA] = TenantA;
        ScopeTenants[ScopeB] = TenantB;
        Assert.False(Invoke("access.scopes", arguments, User.ToString()).IsError);
        Assert.Equal([$"{User}|items.write|{TenantA}", $"{User}|items.write|{TenantB}"], Asked);
        Assert.Equal(interleaved, Access);
        Assert.Equal(["access", "access", "access", "access", "stage", "stage", "permission", "permission", "action"],
            Order);

        Reset();
        ScopeTenants[ScopeA] = TenantA;
        ScopeTenants[ScopeB] = TenantB;
        Decide = (_, _, tenant) => tenant == TenantA;
        AssertRefused(Invoke("access.scopes", arguments, User.ToString()));
        Assert.Equal([$"{User}|items.write|{TenantA}", $"{User}|items.write|{TenantB}"], Asked);
        Assert.Equal(interleaved, Access);
        Assert.Equal(["access", "access", "access", "access", "stage", "stage", "permission", "permission"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F01] a scope's tenant and a tenant argument are both asked, the declared "
        + "tenant argument first: the scope's tenant does not stand in for the argument")]
    public void The_scope_tenant_and_the_tenant_argument_are_both_asked()
    {
        var arguments = $$"""{"tenantId":"{{TenantB}}","scopeId":"{{ScopeA}}"}""";
        Reset();
        ScopeTenant = TenantA;
        Assert.False(Invoke("scope.both", arguments, User.ToString()).IsError);
        Assert.Equal([$"{User}|items.write|{TenantB}", $"{User}|items.write|{TenantA}"], Asked);
        Assert.Equal(["access", "access", "access", "stage", "stage", "permission", "permission", "action"], Order);

        Reset();
        ScopeTenant = TenantA;
        Decide = (_, _, tenant) => tenant == TenantA;
        AssertRefused(Invoke("scope.both", arguments, User.ToString()));
        Assert.Equal([$"{User}|items.write|{TenantB}"], Asked);
        Assert.Equal(["access", "access", "access", "stage", "stage", "permission"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F21] the same tenant is asked once, however many arguments name it")]
    public void An_equal_tenant_is_asked_once()
    {
        var arguments = $$"""{"tenantA":"{{TenantA}}","tenantB":"{{TenantA}}"}""";
        Reset();
        var answer = Invoke("access.same", arguments, User.ToString());

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(1, McpSecurityFixtures.Ran);
        Assert.Equal([$"{User}|items.write|{TenantA}"], Asked);
        Assert.Equal(["access", "access", "stage", "stage", "permission", "action"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F03][R2-F09] an empty tenant or scope id is refused before any gate or "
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
            AssertRefused(Invoke(tool, arguments, User.ToString()));
            Assert.Empty(Access);
            Assert.Empty(Asked);
            Assert.Empty(Order);
        }
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F03] a scope whose tenant is the empty id is refused and the authorizer "
        + "is not asked")]
    public void An_empty_scope_tenant_is_refused()
    {
        Reset();
        ScopeTenant = Guid.Empty;
        AssertRefused(Invoke("scope.perm", Scope(ScopeA), User.ToString()));

        Assert.Empty(Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F12] gate, stage and permission in one call: each refuses in its own "
        + "position and the later ones are not reached")]
    public void The_gates_refuse_in_order()
    {
        var arguments = Tenant(TenantA);
        Reset();
        Member = true;
        Assert.False(Invoke("order.all", arguments, User.ToString()).IsError);
        Assert.Equal(["access", "stage", "permission", "action"], Order);

        Reset();
        AssertRefused(Invoke("order.all", arguments, User.ToString()));
        Assert.Equal(["access"], Order);

        Reset();
        Member = true;
        StageAnswer = _ => false;
        Invoke("order.all", arguments, User.ToString());
        Assert.Equal(["access", "stage"], Order);

        Reset();
        Member = true;
        Decide = (_, _, _) => false;
        AssertRefused(Invoke("order.all", arguments, User.ToString()));
        Assert.Equal(["access", "stage", "permission"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F20] the denial row names the tenant that was refused: a scope's tenant "
        + "(with the scope, as the declared form files it) and a tenant argument, either one")]
    public void The_denial_row_names_the_refused_tenant()
    {
        var arguments = $$"""{"tenantId":"{{TenantB}}","scopeId":"{{ScopeA}}","itemId":"{{Item}}"}""";
        Reset();
        ScopeTenant = TenantA;
        Decide = (_, _, tenant) => tenant != TenantA;
        AssertRefused(Invoke("scope.audit", arguments, User.ToString()));
        Assert.Equal([$"{User}|items.write|{TenantB}", $"{User}|items.write|{TenantA}"], Asked);
        Assert.Equal(new PermissionDenialAudit(User, TenantA, ScopeA, "item", Item, "write"), Assert.Single(Denials));

        Reset();
        ScopeTenant = TenantA;
        Decide = (_, _, tenant) => tenant != TenantB;
        AssertRefused(Invoke("scope.audit", arguments, User.ToString()));
        Assert.Equal([$"{User}|items.write|{TenantB}"], Asked);
        Assert.Equal(new PermissionDenialAudit(User, TenantB, null, "item", Item, "write"), Assert.Single(Denials));

        Reset();
        ScopeTenant = TenantA;
        Assert.False(Invoke("scope.audit", arguments, User.ToString()).IsError);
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
            AssertRefused(Invoke(tool, arguments, User.ToString()));
            Assert.Empty(Access);
            Assert.Empty(Asked);
            Assert.Empty(Denials);
            Assert.Empty(Order);
        }

        Reset();
        var valid = Invoke("access.text", $$"""{"tenantA":"{{TenantA}}","tenantB":"{{TenantB}}"}""", User.ToString());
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
        AssertRefused(Invoke("access.two", arguments, User.ToString()));
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}", $"CanAccessTenant|{User}|{TenantB}"], Access);

        Reset();
        DeniedTenants.Add(TenantA);
        AssertRefused(Invoke("access.two", arguments, User.ToString()));
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R3-F09] denying only the second scope refuses the call before the stage and "
        + "the permission are reached; the first scope's tenant was read before the second was asked")]
    public void The_second_scope_denial_refuses()
    {
        var arguments = $$"""{"scopeA":"{{ScopeA}}","scopeB":"{{ScopeB}}"}""";
        Reset();
        ScopeTenants[ScopeA] = TenantA;
        ScopeTenants[ScopeB] = TenantB;
        DeniedScopes.Add(ScopeB);
        AssertRefused(Invoke("access.scopes", arguments, User.ToString()));

        Assert.Equal(
            [$"CanAccessScope|{User}|{ScopeA}", $"ScopeTenantId|{ScopeA}", $"CanAccessScope|{User}|{ScopeB}"], Access);
        Assert.Empty(Asked);
        Assert.Equal(["access", "access", "access"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R3-F10] a tool with a tenant and a scope asks both: refusing only the scope, "
        + "or only the tenant, refuses; both held runs")]
    public void The_tenant_and_the_scope_are_both_asked()
    {
        var arguments = $$"""{"tenantId":"{{TenantB}}","scopeId":"{{ScopeA}}"}""";
        Reset();
        DeniedScopes.Add(ScopeA);
        AssertRefused(Invoke("scope.both", arguments, User.ToString()));
        Assert.Equal([$"CanAccessTenant|{User}|{TenantB}", $"CanAccessScope|{User}|{ScopeA}"], Access);
        Assert.Empty(Asked);
        Assert.Equal(["access", "access"], Order);

        Reset();
        DeniedTenants.Add(TenantB);
        AssertRefused(Invoke("scope.both", arguments, User.ToString()));
        Assert.Equal([$"CanAccessTenant|{User}|{TenantB}"], Access);
        Assert.Equal(["access"], Order);

        Reset();
        ScopeTenant = TenantA;
        Assert.False(Invoke("scope.both", arguments, User.ToString()).IsError);
        Assert.Equal(
            [$"CanAccessTenant|{User}|{TenantB}", $"CanAccessScope|{User}|{ScopeA}", $"ScopeTenantId|{ScopeA}"],
            Access);
        Assert.Equal(["access", "access", "access", "stage", "stage", "permission", "permission", "action"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R3-F12] the scope's tenant and a tenant argument that name the same tenant "
        + "are asked once")]
    public void A_scope_tenant_equal_to_the_argument_is_asked_once()
    {
        Reset();
        ScopeTenant = TenantB;
        var answer = Invoke("scope.both", $$"""{"tenantId":"{{TenantB}}","scopeId":"{{ScopeA}}"}""", User.ToString());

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
        AssertRefused(Invoke("perm.null", "{}", User.ToString()));
        Assert.Equal([$"{User}||"], Asked);
        Assert.Equal(["stage", "permission"], Order);

        Reset();
        Assert.Equal("Unauthorized", Invoke("perm.null", "{}", null).Text);
        Assert.Empty(Asked);
    }

    // The generators of a fixture of skip controllers: the tools of the MCP generator and its wrappers' text with the
    // white space removed.
    private static readonly Lazy<GeneratorCompileHarness.Outcome> SkipRun = new(() =>
        PortedDeclaredFixtures.RunAll(DeclaredVariant("""
            [Authorize]
            [ApiController("a", SkipResourceGates = true)]
            public class Skipping
            {
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("t.skip", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Skip(Guid tenantId) => Act.Run();
            }

            [Authorize]
            [ApiController("c", SkipResourceGates = true)]
            public class SkippingScoped
            {
                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("t.skipscope", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> SkipScope(Guid scopeId) => Act.Run();
            }

            [Authorize]
            [ApiController("b")]
            public class Resolving
            {
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("t.res", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Res(Guid tenantId) => Act.Run();
            }

            [Authorize]
            [ApiController("d", SkipResourceGates = true)]
            public class SkippingPermitted
            {
                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("t.skipperm", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> SkipPerm(Guid tenantId) => Act.Run();
            }
            """), "SecSkip"));

    private static string SkipWrapper(string method)
    {
        var run = SkipRun.Value;
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        return System.Text.RegularExpressions.Regex.Replace(
            Wrapper(run.Text("ApiLite.McpTools.g.cs"), method), @"\s+", "");
    }

    [Fact(DisplayName = "[SEC][APIL-27][R3-F13][R4-F01][R4-F09][APIL-198] generated text, the declared form: the "
        + "skip flag of a controller does not remove the model's Reach question from the wrapper of its MCP tool "
        + "(Legacy: it did), and the permission of a scope tool is still asked for the scope's tenant")]
    public void The_skip_flag_does_not_remove_the_reach_question_from_the_generated_text()
    {
        var skip = SkipWrapper("TSkipTool");
        var scoped = SkipWrapper("TSkipscopeTool");
        var resolving = SkipWrapper("TResTool");

        // What does not depend on the skip flag: a tool of a controller that does not skip asks the model's Reach
        // question, and the permission of a scope tool of a skip controller is still asked, for the scope's tenant.
        Assert.Contains(".CanAccessTenant(__uid,__m0.Value)", resolving, StringComparison.Ordinal);
        Assert.Contains(".ScopeTenantId(__m0.Value)", scoped, StringComparison.Ordinal);
        Assert.Contains(".HasPermissionAsync(__user,\"items.write\",", scoped, StringComparison.Ordinal);

        // SKIP-1: pins today's declared text; APIL-199 flips these lines to DoesNotContain (the Legacy rows asserted
        // their absence: a skip controller has no default question on MCP, as on REST).
        Assert.Contains(".CanAccessTenant(__uid,__m0.Value)", skip, StringComparison.Ordinal);
        Assert.Contains(".CanAccessScope(__uid,__m0.Value)", scoped, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27][QA-R1][APIL-198] generated text, the declared form: a tool of a controller "
        + "that skips resource gates, with a permission and a tenant argument, asks the tenant's Reach question and "
        + "the permission about that tenant")]
    public void The_skip_flag_with_a_permission_still_asks_the_tenant_argument()
    {
        var wrapper = SkipWrapper("TSkippermTool");

        // What does not depend on the skip flag: the tenant argument is read and the permission is asked about it.
        Assert.Contains("McpArgs.GidN(__a,\"tenantId\")", wrapper, StringComparison.Ordinal);
        Assert.Contains(".HasPermissionAsync(__user,\"items.write\",__m0)", wrapper, StringComparison.Ordinal);

        // SKIP-1: pins today's declared text; APIL-199 flips these lines to DoesNotContain (the Legacy row asserted
        // that the default question is absent).
        Assert.Contains(".CanAccessTenant(__uid,__m0.Value)", wrapper, StringComparison.Ordinal);
        Assert.True(
            wrapper.IndexOf(".CanAccessTenant(", StringComparison.Ordinal)
            < wrapper.IndexOf(".HasPermissionAsync(", StringComparison.Ordinal), wrapper);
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
            AssertRefused(Invoke("access.scopes", arguments, User.ToString()));
            Assert.Empty(Asked);
            Assert.Equal(
                [
                    $"CanAccessScope|{User}|{ScopeA}", $"ScopeTenantId|{ScopeA}", $"CanAccessScope|{User}|{ScopeB}",
                    $"ScopeTenantId|{ScopeB}",
                ], Access);
            Assert.Equal(["access", "access", "access", "access", "stage", "stage"], Order);
        }

        Reset();
        ScopeTenants[ScopeA] = TenantA;
        ScopeTenants[ScopeB] = TenantB;
        Assert.False(Invoke("access.scopes", arguments, User.ToString()).IsError);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }
}
