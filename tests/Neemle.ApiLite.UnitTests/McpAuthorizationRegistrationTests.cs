using System.Text.RegularExpressions;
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
        Compile(DeclaredPlainVariant(tools), loaded: true).Registration;

    // The services the declared form asks for (APIL-192): the model service of the two declared models and the denial
    // audit. They take the place of ITenantAccess and IPermissionDenialAudit, which the Legacy form asked for.
    private static readonly string ModelService = typeof(McpSecurityFixtures.DeclaredAccess).FullName!;
    private static readonly string DenialAudit = typeof(McpSecurityFixtures.DeclaredAudit).FullName!;

    private const string Private = """
        public class T
        {
            [Authorize]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("t.auth", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Auth() => Act.Run();

            [RequirePermission("p")]
            [AuditPermissionDenial("item", "write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("t.perm", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Perm(Guid tenantId) => Act.Run();
        }
        """;

    private const string Public = """
        public class T
        {
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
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
            new[] { "Neemle.ApiLite.IAuthenticator", "Neemle.ApiLite.IAuthorizer", ModelService, DenialAudit },
            needs.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("T.Auth (MCP tool t.auth)", needs["Neemle.ApiLite.IAuthenticator"], StringComparison.Ordinal);
        Assert.Contains("T.Perm (MCP tool t.perm)", needs["Neemle.ApiLite.IAuthenticator"], StringComparison.Ordinal);
        Assert.DoesNotContain("t.auth", needs["Neemle.ApiLite.IAuthorizer"], StringComparison.Ordinal);
        Assert.Equal("T.Perm (MCP tool t.perm)", needs[DenialAudit]);
        Assert.Equal("T.Perm (MCP tool t.perm)", needs[ModelService]);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a host of public tools adds no requirement and its registration is unchanged, "
        + "unless its project declares a denial audit: then it needs that service alone (APIL-111)")]
    public void A_public_host_adds_none()
    {
        var unaudited = Regex.Replace(DeclaredVariant(Public), @"\[assembly: ApiLiteDenialAudit\([^\]]*\]", "");
        var built = Compile(unaudited, loaded: true);

        Assert.Null(built.Registration.Requires);
        Assert.DoesNotContain("ApiLiteRequirement", built.RegistrationText, StringComparison.Ordinal);
        var need = Assert.Single(Compile(DeclaredVariant(Public), loaded: true).Registration.Requires!);
        Assert.Equal((DenialAudit, "Sec.SecMcp (MCP refusals)"), (need.Service.FullName, need.NeededBy));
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
            .AddSingleton<McpSecurityFixtures.DeclaredAccess>()
            .AddSingleton<McpSecurityFixtures.DeclaredAudit>()
            .BuildServiceProvider().GetRequiredService<IServiceProviderIsService>();

        var missing = ApiLiteExtensions.Missing(bare, [], [registration]);

        Assert.Equal(4, missing.Count);
        Assert.Contains(missing, m => m.StartsWith("- Neemle.ApiLite.IAuthenticator, needed by "
            + "", StringComparison.Ordinal)
            && m.Contains("T.Auth (MCP tool t.auth)", StringComparison.Ordinal));
        Assert.Empty(ApiLiteExtensions.Missing(full, [], [registration]));
    }

    [Fact(DisplayName = "[SEC][APIL-27][F03] a tool carrying a tenant-role gate needs the model service, naming "
        + "the tool; a permission tool alone does not")]
    public void A_role_gate_needs_the_tenant_access()
    {
        var owner = Compile(DeclaredVariant("""
            [Authorize]
            public class T
            {
                [SecOwner]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("t.owner", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Owner(Guid tenantId) => Act.Run();
            }
            """), loaded: true);
        var needs = owner.Registration.Requires!
            .ToDictionary(r => r.Service.FullName!, r => r.NeededBy, StringComparer.Ordinal);

        Assert.Equal("T.Owner (MCP tool t.owner)", needs[ModelService]);
        Assert.Contains(".TenantOwner(", owner.Tools, StringComparison.Ordinal);
        Assert.DoesNotContain("Neemle.ApiLite.IAuthorizer", needs.Keys);
        var privateOnly = Loaded("""
            public class T
            {
                [RequirePermission("p")]
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("t.free", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Free() => Act.Run();
            }
            """).Requires!.Select(r => r.Service.FullName);
        Assert.DoesNotContain(ModelService, privateOnly);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F01] a permission tool that declares a scope model needs the model service, "
        + "naming the tool")]
    public void A_scope_bound_permission_needs_the_tenant_access()
    {
        var needs = Loaded("""
            public class T
            {
                [RequirePermission("p")]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("t.scope", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Scoped(Guid scopeId) => Act.Run();
            }
            """).Requires!.ToDictionary(r => r.Service.FullName!, r => r.NeededBy, StringComparer.Ordinal);

        Assert.Equal("T.Scoped (MCP tool t.scope)", needs[ModelService]);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F04][R2-F15] an authenticated tool with a tenant or a scope argument "
        + "needs the model service for the default question, naming the tool; a public one does not")]
    public void The_default_question_needs_the_tenant_access()
    {
        var needs = Loaded("""
            public class T
            {
                [Authorize]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("t.tenant", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Tenant(Guid tenantId) => Act.Run();

                [Authorize]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("t.scope", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Scope(Guid scopeId) => Act.Run();

                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("t.open", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Open(Guid tenantId) => Act.Run();
            }
            """).Requires!.ToDictionary(r => r.Service.FullName!, r => r.NeededBy, StringComparer.Ordinal);

        var access = needs[ModelService];
        Assert.Contains("T.Tenant (MCP tool t.tenant)", access, StringComparison.Ordinal);
        Assert.Contains("T.Scope (MCP tool t.scope)", access, StringComparison.Ordinal);
        Assert.DoesNotContain("t.open", access, StringComparison.Ordinal);
    }

    private sealed class Authenticator : IAuthenticator
    {
        public string? Authenticate(Microsoft.AspNetCore.Http.HttpContext ctx) => null;
    }
}
