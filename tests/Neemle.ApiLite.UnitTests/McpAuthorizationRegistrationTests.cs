using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27: a host with a private MCP tool refuses to start without the services the tool's gates need.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpAuthorizationRegistrationTests
{
    private static ApiLiteMcpHostRegistration Loaded(string tools) =>
        Compile(Variant(tools), loaded: true).Registration;

    private const string Private = """
        public class T
        {
            [Authorize]
            [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
            [McpTool("t.auth", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Auth() => Act.Run();

            [RequirePermission("p")]
            [AuditPermissionDenial("item", "write")]
            [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
            [McpTool("t.perm", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Perm(Guid tenantId) => Act.Run();
        }
        """;

    private const string Public = """
        public class T
        {
            [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
            [McpTool("t.open", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Open() => Act.Run();
        }
        """;

    [Fact(DisplayName = "[SEC][APIL-27] a private MCP tool registers the services its gates need, each "
        + "naming the tool")]
    public void A_private_tool_registers_its_needs()
    {
        var needs = Loaded(Private).Requires!
            .ToDictionary(r => r.Service.FullName!, r => r.NeededBy, StringComparer.Ordinal);

        Assert.Equal(
            new[]
            {
                "Neemle.ApiLite.IAuthenticator", "Neemle.ApiLite.IAuthorizer",
                "Neemle.ApiLite.IPermissionDenialAudit", "Neemle.ApiLite.ITenantAccess",
            },
            needs.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("T.Auth (MCP tool t.auth)", needs["Neemle.ApiLite.IAuthenticator"], StringComparison.Ordinal);
        Assert.Contains("T.Perm (MCP tool t.perm)", needs["Neemle.ApiLite.IAuthenticator"], StringComparison.Ordinal);
        Assert.DoesNotContain("t.auth", needs["Neemle.ApiLite.IAuthorizer"], StringComparison.Ordinal);
        Assert.Equal("T.Perm (MCP tool t.perm)", needs["Neemle.ApiLite.IPermissionDenialAudit"]);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a host of public tools adds no requirement and its registration is unchanged")]
    public void A_public_host_adds_none()
    {
        var built = Compile(Variant(Public), loaded: true);

        Assert.Null(built.Registration.Requires);
        Assert.DoesNotContain("ApiLiteRequirement", built.RegistrationText, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27] the start-up check names each missing service once, with the private "
        + "tools that need it, and passes when all are registered")]
    public void The_startup_check_names_the_tools()
    {
        var registration = Loaded(Private);
        var bare = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceProviderIsService>();
        var full = new ServiceCollection()
            .AddSingleton<IAuthenticator, Authenticator>()
            .AddSingleton<IAuthorizer, McpSecurityFixtures.Authorizer>()
            .AddSingleton<IPermissionDenialAudit, McpSecurityFixtures.Audit>()
            .AddSingleton<ITenantAccess, McpSecurityFixtures.TenantAccessDouble>()
            .BuildServiceProvider().GetRequiredService<IServiceProviderIsService>();

        var missing = ApiLiteExtensions.Missing(bare, [], [registration]);

        Assert.Equal(4, missing.Count);
        Assert.Contains(missing, m => m.StartsWith("- Neemle.ApiLite.IAuthenticator, needed by "
            + "", StringComparison.Ordinal)
            && m.Contains("T.Auth (MCP tool t.auth)", StringComparison.Ordinal));
        Assert.Empty(ApiLiteExtensions.Missing(full, [], [registration]));
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] a tool carrying a tenant-role gate needs ITenantAccess, naming "
        + "the tool; a permission tool alone does not")]
    public void A_role_gate_needs_the_tenant_access()
    {
        var needs = Loaded("""
            [Authorize]
            public class T
            {
                [RequireTenantOwner]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("t.owner", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Owner(Guid tenantId) => Act.Run();
            }
            """).Requires!.ToDictionary(r => r.Service.FullName!, r => r.NeededBy, StringComparer.Ordinal);

        Assert.Equal("T.Owner (MCP tool t.owner)", needs["Neemle.ApiLite.ITenantAccess"]);
        Assert.DoesNotContain("Neemle.ApiLite.IAuthorizer", needs.Keys);
        var privateOnly = Loaded("""
            public class T
            {
                [RequirePermission("p")]
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("t.free", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Free() => Act.Run();
            }
            """).Requires!.Select(r => r.Service.FullName);
        Assert.DoesNotContain("Neemle.ApiLite.ITenantAccess", privateOnly);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F01] a permission tool that declares a ScopeArg needs ITenantAccess, "
        + "naming the tool")]
    public void A_scope_bound_permission_needs_the_tenant_access()
    {
        var needs = Loaded("""
            public class T
            {
                [RequirePermission("p")]
                [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId")]
                [McpTool("t.scope", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Scoped(Guid scopeId) => Act.Run();
            }
            """).Requires!.ToDictionary(r => r.Service.FullName!, r => r.NeededBy, StringComparer.Ordinal);

        Assert.Equal("T.Scoped (MCP tool t.scope)", needs["Neemle.ApiLite.ITenantAccess"]);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F04][R2-F15] an authenticated tool with a tenant or a scope argument "
        + "needs ITenantAccess for the default question, naming the tool; a public one does not")]
    public void The_default_question_needs_the_tenant_access()
    {
        var needs = Loaded("""
            public class T
            {
                [Authorize]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("t.tenant", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Tenant(Guid tenantId) => Act.Run();

                [Authorize]
                [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId")]
                [McpTool("t.scope", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Scope(Guid scopeId) => Act.Run();

                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("t.open", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Open(Guid tenantId) => Act.Run();
            }
            """).Requires!.ToDictionary(r => r.Service.FullName!, r => r.NeededBy, StringComparer.Ordinal);

        var access = needs["Neemle.ApiLite.ITenantAccess"];
        Assert.Contains("T.Tenant (MCP tool t.tenant)", access, StringComparison.Ordinal);
        Assert.Contains("T.Scope (MCP tool t.scope)", access, StringComparison.Ordinal);
        Assert.DoesNotContain("t.open", access, StringComparison.Ordinal);
    }

    private sealed class Authenticator : IAuthenticator
    {
        public string? Authenticate(Microsoft.AspNetCore.Http.HttpContext ctx) => null;
    }
}
