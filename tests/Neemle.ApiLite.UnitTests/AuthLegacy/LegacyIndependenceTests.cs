using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.LegacyHost;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

// APIL-156 (A1c) AC2: the surfaces are independent. As soon as one is configured the other does not inherit the host's
// IAuthenticator; UseRegisteredAuthenticator() wraps it on that surface only; None() never restores it.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class LegacyIndependenceTests
{
    [Theory(DisplayName = "[SEC][UC-029] [APIL-156 AC2a] Auth.Rest configured only, an IAuthenticator registered, a protected MCP tool: start-up is refused naming the surface and the tool, in either registration order")]
    [InlineData(true)]
    [InlineData(false)]
    public void An_unconfigured_surface_does_not_inherit_the_host_authenticator(bool first)
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => Start(
            new CountingAuthenticator("u"), first, o => o.Auth.Rest.Use(new TokenProvider("t", "x", "x")), capture: new CaptureMcpHost()));

        Assert.Contains("Auth.Mcp", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("Cap.Tool", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("UseRegisteredAuthenticator()", thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Auth.Rest.UseRegisteredAuthenticator", thrown.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-156 AC2a] the same holds for REST when only Auth.Mcp is configured")]
    [InlineData(true)]
    [InlineData(false)]
    public void The_rule_holds_for_the_other_surface(bool first)
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => Start(
            new CountingAuthenticator("u"), first, o => o.Auth.Mcp.Use(new TokenProvider("t", "x", "x")), capture: new CaptureMcpHost()));

        Assert.Contains("Auth.Rest", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("ChainController.Protected", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("Auth.Rest.UseRegisteredAuthenticator()", thrown.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-156 AC2b] Auth.Mcp.UseRegisteredAuthenticator() makes that surface start and authenticate with the host's authenticator, in either registration order")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_registered_authenticator_can_be_used_explicitly(bool first)
    {
        var counting = new CountingAuthenticator("host-user");
        var capture = new CaptureMcpHost();
        var host = Start(counting, first, o =>
        {
            o.Auth.Rest.Use(new TokenProvider("t", "x", "x"));
            o.Auth.Mcp.UseRegisteredAuthenticator();
        }, capture: capture);

        var reply = await CallTool(host);

        Assert.Equal(200, reply.Status);
        Assert.Equal("host-user", capture.Caller!.UserId);
        Assert.Equal("bearer", capture.Caller.Principal!.Scheme);
        Assert.Equal(1, counting.Count);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-156 AC2b] an explicit UseRegisteredAuthenticator() is fail-closed: no user, a blank user and a throwing authenticator are all a 401 with no challenge")]
    [InlineData("none")]
    [InlineData("blank")]
    [InlineData("throw")]
    public async Task The_explicit_provider_is_fail_closed(string answer)
    {
        IAuthenticator authenticator = answer switch
        {
            "none" => new CountingAuthenticator(null),
            "blank" => new CountingAuthenticator(" "),
            _ => new ThrowingAuthenticator(),
        };
        var capture = new CaptureMcpHost();
        var host = Start(authenticator, options: o =>
        {
            o.Auth.Rest.Use(new TokenProvider("t", "x", "x"));
            o.Auth.Mcp.UseRegisteredAuthenticator();
        }, capture: capture);

        var reply = await CallTool(host);

        Assert.Equal(401, reply.Status);
        Assert.Equal(UnauthorizedGolden, reply.Body);
        Assert.Null(reply.Challenge);
        Assert.Equal(0, capture.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-156 AC2b] UseRegisteredAuthenticator() with no IAuthenticator registered starts and refuses every request")]
    public async Task The_explicit_provider_without_an_authenticator_refuses()
    {
        var capture = new CaptureMcpHost();
        var host = Start(null, options: o => o.Auth.Mcp.UseRegisteredAuthenticator(), rest: false, capture: capture);

        var reply = await CallTool(host);

        Assert.Equal(401, reply.Status);
        Assert.Equal(0, capture.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-156 AC2c] an explicit None() never restores the legacy authenticator: a surface with protected sites is refused, in either registration order")]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void None_never_restores_legacy(bool first, bool mcpSurface)
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => Start(
            new CountingAuthenticator("u"), first, o =>
            {
                if (mcpSurface)
                {
                    o.Auth.Rest.Use(new TokenProvider("t", "x", "x"));
                    o.Auth.Mcp.None();
                }
                else
                {
                    o.Auth.Rest.None();
                    o.Auth.Mcp.Use(new TokenProvider("t", "x", "x"));
                }
            }, capture: new CaptureMcpHost()));

        Assert.Contains(mcpSurface ? "Auth.Mcp has no provider" : "Auth.Rest has no provider", thrown.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-156 AC2c] an explicit None() on both surfaces is not legacy either")]
    public void None_on_both_surfaces_is_not_legacy()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => Start(
            new CountingAuthenticator("u"), options: o =>
            {
                o.Auth.Rest.None();
                o.Auth.Mcp.None();
            }, capture: new CaptureMcpHost()));

        Assert.Contains("Auth.Rest has no provider", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("Auth.Mcp has no provider", thrown.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-156 AC2d] AddApiLite before or after the host's AddSingleton<IAuthenticator> gives the same outcome: the refusal and the explicit start")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Both_orders_give_the_same_outcome(bool first)
    {
        Assert.Throws<InvalidOperationException>(() => Start(
            new CountingAuthenticator("u"), first, o => o.Auth.Rest.Use(new TokenProvider("t", "x", "x")), capture: new CaptureMcpHost()));

        var host = Start(new CountingAuthenticator("u"), first, o =>
        {
            o.Auth.Rest.Use(new TokenProvider("t", "x", "x"));
            o.Auth.Mcp.UseRegisteredAuthenticator();
        }, capture: new CaptureMcpHost());

        Assert.Equal(200, (await CallTool(host)).Status);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-156 AC2e] a credential valid only on the REST list is refused on MCP, and the reverse")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_credential_does_not_cross_surfaces(bool first)
    {
        var capture = new CaptureMcpHost();
        var host = Start(new TokenAuthenticator("host-tok", "host-user"), first, o =>
        {
            o.Auth.Rest.Use(new TokenProvider("rest", "rest-tok", "rest-user"));
            o.Auth.Mcp.Use(new TokenProvider("mcp", "mcp-tok", "mcp-user"));
        }, capture: capture);

        Assert.Equal(200, (await GetProtected(host, "rest-tok")).Status);
        Assert.Equal(401, (await GetProtected(host, "mcp-tok")).Status);
        Assert.Equal(401, (await GetProtected(host, "host-tok")).Status);
        Assert.Equal(200, (await CallTool(host, "mcp-tok")).Status);
        Assert.Equal("mcp-user", capture.Caller!.UserId);
        Assert.Equal(401, (await CallTool(host, "rest-tok")).Status);
        Assert.Equal(401, (await CallTool(host, "host-tok")).Status);
        Assert.Equal(1, capture.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-156 AC2e] a credential the host's authenticator admits is not admitted on a surface that lists another provider, and is on the surface that wraps the host")]
    public async Task The_host_credential_is_for_the_wrapped_surface_only()
    {
        var capture = new CaptureMcpHost();
        var host = Start(new TokenAuthenticator("host-tok", "host-user"), options: o =>
        {
            o.Auth.Rest.Use(new TokenProvider("rest", "rest-tok", "rest-user"));
            o.Auth.Mcp.UseRegisteredAuthenticator();
        }, capture: capture);

        Assert.Equal(401, (await GetProtected(host, "host-tok")).Status);
        Assert.Equal(401, (await CallTool(host, "rest-tok")).Status);
        Assert.Equal(200, (await CallTool(host, "host-tok")).Status);
        Assert.Equal("host-user", capture.Caller!.UserId);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-156 AC2a] Missing: a registered IAuthenticator satisfies a surface only while no surface is configured, and the other services are unaffected")]
    public void Missing_follows_the_independence_rule()
    {
        var registered = new Registered(typeof(IAuthenticator), typeof(IAuthorizer));
        var modules = new[] { Module("A", Protected("Rest.Action"), new ApiLiteRequirement(typeof(IAuthorizer), "Rest.Gate")) };
        var hosts = new[] { Host("A", Protected("Mcp.Tool")) };

        Assert.Empty(ApiLiteExtensions.Missing(registered, modules, hosts, new ApiLiteAuthOptions()));
        Assert.Empty(ApiLiteExtensions.Missing(registered, modules, hosts, null));

        var rest = new ApiLiteAuthOptions();
        rest.Rest.Use(new TokenProvider("t", "x", "x"));
        var line = Assert.Single(ApiLiteExtensions.Missing(registered, modules, hosts, rest));
        Assert.Contains("needed by A: Mcp.Tool", line, StringComparison.Ordinal);
        Assert.Contains("Auth.Mcp", line, StringComparison.Ordinal);
        Assert.DoesNotContain("Register an implementation", line, StringComparison.Ordinal);

        var both = new ApiLiteAuthOptions();
        both.Rest.None();
        var together = Assert.Single(ApiLiteExtensions.Missing(registered, modules, hosts, both));
        Assert.Contains("A: Rest.Action; A: Mcp.Tool", together, StringComparison.Ordinal);
        Assert.Contains("Auth.Rest and Auth.Mcp", together, StringComparison.Ordinal);

        var none = ApiLiteExtensions.Missing(new Registered(typeof(IAuthorizer)), modules, hosts, rest);
        Assert.Contains("Register an implementation", Assert.Single(none), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-156 AC2a] a registered host authenticator behind an unconfigured surface is still served when the surface has no protected site")]
    public async Task An_unprotected_surface_starts_beside_a_configured_one()
    {
        var host = ChainHost.Start(
            o => o.Auth.Rest.Use(new TokenProvider("rest", "rest-tok", "rest-user")), host: new CountingAuthenticator("u"),
            protectedMcp: false);

        Assert.Equal(200, (await GetProtected(host, "rest-tok")).Status);
        Assert.Equal(200, (await host.Rpc()).Status);
    }
}
