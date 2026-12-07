// APIL-27 FULL round 2 N2-1 (DEV rows around the reviewer artifact A14)
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// The admission stage of an MCP call reads the same RequestFacts a REST request hands it: the tenant of the tenant
// argument, the scope of the scope argument and the tenant that scope belongs to. A stage that refuses by tenant
// refuses the call on MCP as it does on REST (APIL-27, section 803 round 2, finding N2-1).
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpRequestFactsTests
{
    private static readonly Guid User = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantA = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TenantB = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid ScopeA = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid ScopeB = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private sealed record Seen(Guid? Tenant, Guid? Scope);

    // One call with a stage that records the facts it was handed and admits what `admit` says.
    private static (Answer Answer, List<Seen> Seen) Run(
        string tool, string arguments, string? caller, Func<Seen, bool>? admit = null)
    {
        var seen = new List<Seen>();
        StageAnswer = http =>
        {
            var facts = RequestFacts.Of(http);
            var fact = new Seen(facts.TenantId, facts.ScopeId);
            seen.Add(fact);
            return admit?.Invoke(fact) ?? true;
        };
        return (Call(tool, arguments, caller, new Setup(new DefaultHttpContext())), seen);
    }

    private static string Tenant(Guid id) => $$"""{"tenantId":"{{id}}"}""";

    private static string Scope(Guid id) => $$"""{"scopeId":"{{id}}"}""";

    private static void AssertRefusedByTheStage(Answer answer)
    {
        Assert.True(answer.IsError, answer.Wire);
        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal("forbidden", answer.Kind);
        Assert.Equal(0, McpSecurityFixtures.Ran);
        Assert.Empty(Asked);
    }

    [Theory(DisplayName = "[SEC][APIL-27][N2-1] a stage that refuses a tenant refuses a call whose tenant argument "
        + "names it, and the action does not run")]
    [InlineData("access.tenant", false)]
    [InlineData("tenant.perm", false)]
    [InlineData("role.member", true)]
    public void A_stage_refusing_the_tenant_argument_refuses_the_call(string tool, bool member)
    {
        Reset();
        Member = member;
        var (answer, seen) = Run(tool, Tenant(TenantA), User.ToString(), fact => fact.Tenant != TenantA);

        AssertRefusedByTheStage(answer);
        Assert.Equal([new Seen(TenantA, null)], seen);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] the same stage admits a call for another tenant: the stage was told "
        + "which tenant, not told nothing")]
    public void A_stage_refusing_one_tenant_admits_another()
    {
        Reset();
        var (answer, seen) = Run("access.tenant", Tenant(TenantB), User.ToString(), fact => fact.Tenant != TenantA);

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(1, McpSecurityFixtures.Ran);
        Assert.Equal([new Seen(TenantB, null)], seen);
    }

    [Theory(DisplayName = "[SEC][APIL-27][N2-1] a scope tool's stage reads the scope and the tenant the scope belongs "
        + "to, with or without a permission")]
    [InlineData("access.scope")]
    [InlineData("scope.perm")]
    public void A_stage_reads_the_scope_and_its_tenant(string tool)
    {
        Reset();
        ScopeTenants[ScopeA] = TenantA;
        var (answer, seen) = Run(tool, Scope(ScopeA), User.ToString(), fact => fact.Tenant != TenantA);

        AssertRefusedByTheStage(answer);
        Assert.Equal([new Seen(TenantA, ScopeA)], seen);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] a scope that belongs to no tenant is read as the scope alone, and a "
        + "stage that refuses that scope refuses the call")]
    public void A_scope_without_a_tenant_is_stamped_as_a_scope()
    {
        Reset();
        ScopeTenants[ScopeA] = null;
        var (answer, seen) = Run("access.scope", Scope(ScopeA), User.ToString(), fact => fact.Scope != ScopeA);

        AssertRefusedByTheStage(answer);
        Assert.Equal([new Seen(null, ScopeA)], seen);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] a scope-mutate role gate hands the stage the scope and its tenant too")]
    public void A_role_gated_scope_is_stamped()
    {
        Reset();
        CanMutate = true;
        ScopeTenants[ScopeA] = TenantA;
        var (answer, seen) = Run("role.mutate", Scope(ScopeA), User.ToString());

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal([new Seen(TenantA, ScopeA)], seen);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] an optional tenant argument that is absent reaches the stage as no "
        + "tenant, and as the tenant when it is given")]
    public void An_optional_tenant_is_stamped_when_given()
    {
        Reset();
        var (absent, seenAbsent) = Run("access.optional", "{}", User.ToString(), fact => fact.Tenant != TenantA);
        Assert.False(absent.IsError, absent.Wire);
        Assert.Equal([new Seen(null, null)], seenAbsent);

        Reset();
        var (given, seenGiven) = Run(
            "access.optional", Tenant(TenantA), User.ToString(), fact => fact.Tenant != TenantA);
        AssertRefusedByTheStage(given);
        Assert.Equal([new Seen(TenantA, null)], seenGiven);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] a tool with no tenant and no scope reaches the stage once, with no "
        + "facts")]
    public void A_tenant_free_tool_is_stamped_with_nothing()
    {
        Reset();
        var (answer, seen) = Run("class.a", "{}", User.ToString(), fact => fact.Tenant is null);

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal([new Seen(null, null)], seen);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] a public tool that names a tenant and a scope stamps nothing, as a "
        + "public REST route runs no tenant or scope hook")]
    public void A_public_tool_is_stamped_as_a_public_route_is()
    {
        Reset();
        var (answer, seen) = Run(
            "access.public", $$"""{"tenantId":"{{TenantA}}","scopeId":"{{ScopeA}}"}""", null);

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal([new Seen(null, null)], seen);
    }

    [Theory(DisplayName = "[SEC][APIL-27][N2-1][A02] an anonymous caller of a private tool is refused "
        + "'Unauthorized' before the tenancy admission and before the stage")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid")]
    public void An_anonymous_caller_never_reaches_the_stage(string? caller)
    {
        Reset();
        var (answer, seen) = Run("access.tenant", Tenant(TenantA), caller, fact => fact.Tenant != TenantA);

        Assert.True(answer.IsError, answer.Wire);
        Assert.Equal("Unauthorized", answer.Text);
        Assert.Empty(seen);
        Assert.Empty(Order);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] a tenancy admission that refuses answers before the stage is asked")]
    public void A_refused_tenancy_does_not_reach_the_stage()
    {
        Reset();
        TenancyRefusal = "tenant not admitted";
        var (answer, seen) = Run("access.tenant", Tenant(TenantA), User.ToString());

        Assert.True(answer.IsError, answer.Wire);
        Assert.Empty(seen);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] a tool that names two tenants reaches the stage once per tenant, and "
        + "a stage that refuses either one refuses the call")]
    public void Every_tenant_the_tool_names_reaches_the_stage()
    {
        var arguments = $$"""{"tenantA":"{{TenantA}}","tenantB":"{{TenantB}}"}""";
        Reset();
        var (all, seenAll) = Run("access.two", arguments, User.ToString());
        Assert.False(all.IsError, all.Wire);
        Assert.Equal([new Seen(TenantA, null), new Seen(TenantB, null)], seenAll);

        Reset();
        var (second, seenSecond) = Run("access.two", arguments, User.ToString(), fact => fact.Tenant != TenantB);
        AssertRefusedByTheStage(second);
        Assert.Equal([new Seen(TenantA, null), new Seen(TenantB, null)], seenSecond);

        Reset();
        var (first, seenFirst) = Run("access.two", arguments, User.ToString(), fact => fact.Tenant != TenantA);
        AssertRefusedByTheStage(first);
        Assert.Equal([new Seen(TenantA, null)], seenFirst);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] a tool with a tenant argument and a scope reaches the stage for the "
        + "tenant argument and for the scope's tenant, before the permission is asked")]
    public void A_tenant_and_a_scope_both_reach_the_stage()
    {
        var arguments = $$"""{"tenantId":"{{TenantB}}","scopeId":"{{ScopeA}}"}""";
        Reset();
        ScopeTenant = TenantA;
        var (all, seenAll) = Run("scope.both", arguments, User.ToString());
        Assert.False(all.IsError, all.Wire);
        Assert.Equal([new Seen(TenantB, null), new Seen(TenantA, ScopeA)], seenAll);

        foreach (var refused in new[] { TenantA, TenantB })
        {
            Reset();
            ScopeTenant = TenantA;
            var (answer, _) = Run("scope.both", arguments, User.ToString(), fact => fact.Tenant != refused);
            AssertRefusedByTheStage(answer);
        }
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] a tool with two scopes reaches the stage once per scope with that "
        + "scope's tenant")]
    public void Every_scope_the_tool_names_reaches_the_stage()
    {
        var arguments = $$"""{"scopeA":"{{ScopeA}}","scopeB":"{{ScopeB}}"}""";
        Reset();
        ScopeTenants[ScopeA] = TenantA;
        ScopeTenants[ScopeB] = TenantB;
        var (answer, seen) = Run("access.scopes", arguments, User.ToString(), fact => fact.Tenant != TenantB);

        AssertRefusedByTheStage(answer);
        Assert.Equal([new Seen(TenantA, ScopeA), new Seen(TenantB, ScopeB)], seen);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] a scope that belongs to no tenant does not carry the tenant argument's "
        + "tenant into the stage's second question")]
    public void A_scope_without_a_tenant_does_not_inherit_the_previous_tenant()
    {
        Reset();
        ScopeTenant = null;
        var arguments = $$"""{"tenantId":"{{TenantB}}","scopeId":"{{ScopeA}}"}""";
        var (answer, seen) = Run("scope.both", arguments, User.ToString());

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal([new Seen(TenantB, null), new Seen(null, ScopeA)], seen);
    }

    // Tools no shared fixture has: two optional tenants, and an optional scope, on a private class.
    private static readonly Lazy<Built> Optionals = new(() => Compile(Variant("""
        [Authorize]
        public class OptionalTools
        {
            [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantA", AbsentReason = "lists across tenants")]
            [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantB", AbsentReason = "lists across tenants")]
            [McpTool("opt.tenants", Description = "d", Mask = "m",
                View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Tenants(Guid? tenantA, Guid? tenantB) => Act.Run();

            [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId", AbsentReason = "lists across scopes")]
            [McpTool("opt.scope", Description = "d", Mask = "m",
                View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> OnlyScope(Guid? scopeId) => Act.Run();
        }
        """), loaded: true));

    private static (Answer Answer, List<Seen> Seen) RunOptional(
        string tool, string arguments, Func<Seen, bool>? admit = null)
    {
        var seen = new List<Seen>();
        StageAnswer = http =>
        {
            var facts = RequestFacts.Of(http);
            seen.Add(new Seen(facts.TenantId, facts.ScopeId));
            return admit?.Invoke(seen[^1]) ?? true;
        };
        using var provider = new ServiceCollection()
            .AddSingleton<IAuthorizer, Authorizer>()
            .AddSingleton<IPermissionDenialAudit, Audit>()
            .AddSingleton<ITenantAccess, TenantAccessDouble>()
            .AddSingleton<IAdmissionStage, Stage>()
            .BuildServiceProvider();
        using var request = JsonDocument.Parse(
            $$$"""
            {"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}
            """);
        var wire = Optionals.Value.Registration.Create(provider)
            .AnswerAsync("tools/call", request.RootElement.Clone(), "2", new McpCaller(User.ToString()), provider,
                new ApiLiteOptions())
            .GetAwaiter().GetResult();
        return (Read(wire), seen);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] a tool whose tenants are all optional reaches the stage once with no "
        + "facts when none is given, and once for the one that is")]
    public void Optional_tenants_reach_the_stage_for_the_one_given()
    {
        Reset();
        var (none, seenNone) = RunOptional("opt.tenants", "{}");
        Assert.False(none.IsError, none.Wire);
        Assert.Equal([new Seen(null, null)], seenNone);

        Reset();
        var (one, seenOne) = RunOptional(
            "opt.tenants", $$"""{"tenantB":"{{TenantB}}"}""", fact => fact.Tenant != TenantB);
        AssertRefusedByTheStage(one);
        Assert.Equal([new Seen(TenantB, null)], seenOne);

        Reset();
        var (both, seenBoth) = RunOptional("opt.tenants", $$"""{"tenantA":"{{TenantA}}","tenantB":"{{TenantB}}"}""");
        Assert.False(both.IsError, both.Wire);
        Assert.Equal([new Seen(TenantA, null), new Seen(TenantB, null)], seenBoth);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] an optional scope that is not given asks no scope question and reaches "
        + "the stage with no facts; given, it reaches it with the scope and its tenant")]
    public void An_optional_scope_is_stamped_when_given()
    {
        Reset();
        var (none, seenNone) = RunOptional("opt.scope", "{}");
        Assert.False(none.IsError, none.Wire);
        Assert.Equal([new Seen(null, null)], seenNone);
        Assert.Empty(Access);

        Reset();
        ScopeTenants[ScopeA] = TenantA;
        var (given, seenGiven) = RunOptional("opt.scope", Scope(ScopeA), fact => fact.Tenant != TenantA);
        AssertRefusedByTheStage(given);
        Assert.Equal([new Seen(TenantA, ScopeA)], seenGiven);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] generated text: a tool of a controller that skips tenant resolution, "
        + "with no role attribute and no permission, stamps nothing, as REST runs no hook for it")]
    public void A_skipping_tool_is_stamped_as_a_skipping_route_is()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecFacts" + Guid.NewGuid().ToString("N"), Variant("""
                [Authorize]
                [ApiController("a", SkipTenantResolution = true)]
                public class Skipping
                {
                    [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                    [McpTool("t.skip", Description = "d", Mask = "m",
                        View = typeof(ThingView), Serialized = typeof(SecJson))]
                    public Task<Outcome<Thing>> Skip(Guid tenantId) => Act.Run();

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
            new McpToolGenerator(), new RegistrationGenerator(), new ApiGenerator());
        var tools = run.Text("ApiLite.McpTools.g.cs");

        Assert.DoesNotContain("RequestFacts", Wrapper(tools, "TSkipTool"), StringComparison.Ordinal);
        Assert.DoesNotContain("RequestFacts", Wrapper(tools, "TSkipscopeTool"), StringComparison.Ordinal);
        Assert.DoesNotContain("ScopeTenantId", Wrapper(tools, "TSkipscopeTool"), StringComparison.Ordinal);
        Assert.Contains("RequestFacts", Wrapper(tools, "TResTool"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-1] generated text: the stamp is emitted for a private tool that names a "
        + "tenant or a scope and for no other, and it precedes the stage")]
    public void The_stamp_is_emitted_where_the_rest_hook_runs()
    {
        var tools = Fixture.Tools;
        var tenant = Wrapper(tools, "AccessTenantTool");
        Assert.Contains("RequestFacts", tenant, StringComparison.Ordinal);
        Assert.True(tenant.IndexOf("RequestFacts", StringComparison.Ordinal)
            < tenant.IndexOf("AdmitAsync", StringComparison.Ordinal), tenant);
        Assert.Contains("RequestFacts", Wrapper(tools, "AccessScopeTool"), StringComparison.Ordinal);
        Assert.DoesNotContain("RequestFacts", Wrapper(tools, "AccessPublicTool"), StringComparison.Ordinal);
        Assert.DoesNotContain("RequestFacts", Wrapper(tools, "OpenPingTool"), StringComparison.Ordinal);
        Assert.DoesNotContain("RequestFacts", Wrapper(tools, "ClassATool"), StringComparison.Ordinal);
    }
}
