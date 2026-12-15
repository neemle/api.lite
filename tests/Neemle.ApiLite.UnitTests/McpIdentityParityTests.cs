using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27 (§803 F06, F01, F02): the authorizer is handed the same user text on both surfaces, and a null tenant means
// the same on both.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpIdentityParityTests
{
    private const string Upper = "AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE";
    private static readonly Guid Tenant = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private const string RestSource = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "items.write")]

        namespace IdentityRest;

        [ApiController("who")]
        public class WhoController
        {
            [Get("x")]
            [RequirePermission("items.write")]
            public Task<IResult> X() => Task.FromResult(Results.Text("ran", "text/plain"));
        }
        """;

    private static readonly Lazy<Built> Generated = new(() => Build("IdentityRest", RestSource));

    [Fact(DisplayName = "[SEC][APIL-27][F06] the authorizer is handed the user exactly as the authenticator "
        + "spelt it, on REST and on MCP")]
    public async Task Both_surfaces_hand_over_the_same_user_text()
    {
        McpSecurityFixtures.Reset();
        var authorizer = new RecordingAuthorizer(granted: true);
        var services = BaseServices(Upper);
        services.AddSingleton<IAuthorizer>(authorizer);
        var provider = services.BuildServiceProvider();
        var assembly = Generated.Value.Load();
        await InvokeAsync(EndpointFor(assembly, "/api/v1/who/x", provider, expectedCount: 1), provider,
            new Dictionary<string, string>());

        McpSecurityHarness.CallOn(McpSecurityHarness.DeclaredFixture, "mixed.perm", "{}", Upper);

        var rest = Assert.Single(authorizer.Calls).UserId;
        Assert.Equal(Upper, rest);
        Assert.Equal([$"{Upper}|items.write|"], McpSecurityFixtures.Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F01][F02] REST parity: an absent optional tenant argument asks the "
        + "permission with a null tenant; a given one asks with it")]
    public void An_absent_optional_tenant_asks_with_null()
    {
        McpSecurityFixtures.Reset();
        McpSecurityHarness.CallOn(McpSecurityHarness.DeclaredFixture, "tenant.optional", "{}", Upper);
        McpSecurityHarness.CallOn(
            McpSecurityHarness.DeclaredFixture, "tenant.optional", $$"""{"tenantId":"{{Tenant}}"}""", Upper);

        Assert.Equal(
            [$"{Upper}|items.write|", $"{Upper.ToLowerInvariant()}|items.write|{Tenant}"], McpSecurityFixtures.Asked);
    }
}
