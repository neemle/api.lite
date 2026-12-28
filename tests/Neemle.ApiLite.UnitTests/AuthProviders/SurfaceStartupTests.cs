using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.AuthFixtures.DelegationFixture;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class SurfaceStartupTests
{
    private static AuthSurfaceProviders Property(ApiLiteAuthOptions auth, AuthSurface surface) => surface switch
    {
        AuthSurface.Rest => auth.Rest,
        AuthSurface.Mcp => auth.Mcp,
        AuthSurface.Grpc => auth.Grpc,
        AuthSurface.Soap => auth.Soap,
        AuthSurface.WebSocket => auth.WebSocket,
        _ => throw new ArgumentOutOfRangeException(nameof(surface)),
    };

    private static IReadOnlyList<string> Refusals(
        ApiLiteAuthOptions auth, AuthSurface surface, params ApiLiteRequirement[] needs) =>
        AuthStartup.Refusals(auth, asked => asked == surface ? needs : []);

    private static ApiLiteRequirement Restricted(string schemes) =>
        new(typeof(IAuthenticator), "C.Act") { Schemes = schemes };

    private static string Unregistered(AuthSurface surface) =>
        $"Auth.{surface} has a provider named 'jwtBearer' for the ASP.NET authentication scheme 'jwt', which is not "
        + "registered; register its handler through AddAuthentication().";

    private static IReadOnlyList<string> Delegation(ApiLiteAuthOptions auth)
    {
        var services = new FakeSchemeScripts().AddTo(new ServiceCollection().AddLogging(), Oidc);
        using var provider = services.BuildServiceProvider();
        return AspNetDelegationStartup.Refusals(auth, provider, []);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-223 AC4] a bad name and a duplicate name on a new surface are refused, "
        + "naming that surface")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void Names_are_checked_on_a_new_surface(AuthSurface surface)
    {
        var auth = new ApiLiteAuthOptions();
        Property(auth, surface).Use(new StubProvider("a")).Use(new StubProvider("a")).Use(new StubProvider("b c"));

        Assert.Equal(
            [
                $"Auth.{surface} has a provider named 'b c', which is not an OpenAPI component name "
                    + "(letters, digits, '.', '_' and '-').",
                $"Auth.{surface} has more than one provider named 'a'.",
            ],
            Refusals(auth, surface));
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-223 AC4] the resource server marker on a new surface is refused")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void The_resource_server_marker_is_refused_on_a_new_surface(AuthSurface surface)
    {
        var auth = new ApiLiteAuthOptions();
        Property(auth, surface).Use(new StubProvider("web"), o => o.AsResourceServer());

        Assert.Equal(
            [
                $"Auth.{surface} has a provider named 'web' marked AsResourceServer(); "
                    + "only a provider on Auth.Mcp can be an MCP resource server.",
            ],
            Refusals(auth, surface));
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-223 AC4] a new surface set to None() with a protected action is refused")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void Explicitly_no_provider_is_refused_on_a_new_surface(AuthSurface surface)
    {
        var auth = new ApiLiteAuthOptions();
        Property(auth, surface).None();

        Assert.Equal(
            [$"Auth.{surface} has no provider but 1 protected actions need a caller: C.Act."],
            Refusals(auth, surface, Protected("C.Act")));
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-223 AC4] the [Authorize(Scheme)] rules run on every surface")]
    [InlineData(AuthSurface.Rest, "neither Auth.Rest nor Auth.Mcp")]
    [InlineData(AuthSurface.Mcp, "neither Auth.Rest nor Auth.Mcp")]
    [InlineData(AuthSurface.Grpc, null)]
    [InlineData(AuthSurface.Soap, null)]
    [InlineData(AuthSurface.WebSocket, null)]
    public void The_scheme_rules_run_on_every_surface(AuthSurface surface, string? nowhere)
    {
        var auth = new ApiLiteAuthOptions();
        auth.Use(new StubProvider("a"));
        var site = $"Auth.{surface}: C.Act declares [Authorize(Scheme = \"nope\")]";

        Assert.Equal(
            [
                nowhere is null ? $"{site}; 'nope' is a provider of no surface." : $"{site}; 'nope' is a provider of {nowhere}.",
                $"{site}; none of these names is a provider of Auth.{surface}.",
            ],
            Refusals(auth, surface, Restricted("nope")));
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-223 AC4] a name registered only on a new surface is registered somewhere, "
        + "and is not a provider of REST")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void A_name_of_a_new_surface_counts_as_registered(AuthSurface surface)
    {
        var auth = new ApiLiteAuthOptions();
        auth.Rest.Use(new StubProvider("r"));
        Property(auth, surface).Use(new StubProvider("g"));

        Assert.Empty(Refusals(auth, AuthSurface.Rest, Restricted("r,g")));
        Assert.Equal(
            ["Auth.Rest: C.Act declares [Authorize(Scheme = \"g\")]; none of these names is a provider of Auth.Rest."],
            Refusals(auth, AuthSurface.Rest, Restricted("g")));
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-223 AC4] an unknown ASP.NET scheme is refused on each surface")]
    [InlineData(AuthSurface.Rest)]
    [InlineData(AuthSurface.Mcp)]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void An_unknown_scheme_is_refused_on_each_surface(AuthSurface surface)
    {
        var auth = new ApiLiteAuthOptions();
        Property(auth, surface).Use(Provider());

        Assert.Equal([Unregistered(surface)], Delegation(auth));
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-223 AC4] the lines of one check come in the order of the surfaces")]
    public void The_lines_follow_the_order_of_the_surfaces()
    {
        var auth = new ApiLiteAuthOptions();
        auth.WebSocket.Use(Provider());
        auth.Soap.Use(Provider());
        auth.Grpc.Use(Provider());
        auth.Mcp.Use(Provider());
        auth.Rest.Use(Provider());

        Assert.Equal(
            [
                Unregistered(AuthSurface.Rest), Unregistered(AuthSurface.Mcp), Unregistered(AuthSurface.Grpc),
                Unregistered(AuthSurface.Soap), Unregistered(AuthSurface.WebSocket),
            ],
            Delegation(auth));
    }

    [Fact(DisplayName = "[UC-029] [APIL-223 AC4] what Auth.Use gave every surface is reported for Rest and Mcp only, as before")]
    public void A_shared_provider_is_reported_as_before()
    {
        var auth = new ApiLiteAuthOptions();
        auth.Use(Provider()).Use(new StubProvider("b c"));

        Assert.Equal(
            ["Auth.Rest", "Auth.Mcp"],
            AuthStartup.Refusals(auth, [], []).Select(line => line.Split(' ')[0]));
        Assert.Equal([Unregistered(AuthSurface.Rest), Unregistered(AuthSurface.Mcp)], Delegation(auth));
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-223 AC4] a provider added on a new surface is checked against what "
        + "Auth.Use gave that surface")]
    [InlineData(AuthSurface.Grpc, false)]
    [InlineData(AuthSurface.Soap, false)]
    [InlineData(AuthSurface.WebSocket, false)]
    [InlineData(AuthSurface.Grpc, true)]
    [InlineData(AuthSurface.Soap, true)]
    [InlineData(AuthSurface.WebSocket, true)]
    public void An_own_provider_is_checked_with_the_shared_ones(AuthSurface surface, bool registeredAuthenticator)
    {
        var auth = new ApiLiteAuthOptions();
        var shared = new StubProvider("bearer");
        auth.Use(shared);
        if (registeredAuthenticator) Property(auth, surface).UseRegisteredAuthenticator();
        else Property(auth, surface).Use(shared);

        Assert.Equal([$"Auth.{surface} has more than one provider named 'bearer'."], Refusals(auth, surface));
    }

    [Fact(DisplayName = "[UC-029] [APIL-223 AC5] a host that configures REST and MCP only has empty new surfaces, "
        + "which refuse nothing, and it starts")]
    public void Rest_and_mcp_alone_start_as_before()
    {
        var services = new ServiceCollection().AddLogging().AddRouting().AddApiLite(options =>
        {
            options.Auth.Rest.Use(new StubProvider("r"));
            options.Auth.Mcp.Use(new StubProvider("m"));
        });
        var provider = services.BuildServiceProvider();

        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module("SurfaceAsm", Protected("C.Protected")));
            new Routes(provider).MapApiLite();
        });

        var auth = provider.GetRequiredService<ApiLiteOptions>().Auth;
        foreach (var surface in new[] { auth.Grpc, auth.Soap, auth.WebSocket })
        {
            Assert.Equal(AuthSurfaceState.NeverConfigured, surface.State);
            Assert.Empty(surface.Providers);
        }

        Assert.Empty(AuthStartup.Refusals(auth, [Module("asm", Protected("C.Act"))], []));
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-223 AC4] MapApiLite refuses a new surface whose provider it cannot serve")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void MapApiLite_refuses_a_new_surface(AuthSurface surface)
    {
        var services = new ServiceCollection().AddLogging().AddRouting()
            .AddApiLite(options => Property(options.Auth, surface).Use(Provider()));
        var provider = services.BuildServiceProvider();
        Exception? refused = null;

        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module("SurfaceAsm"));
            refused = Record.Exception(() => new Routes(provider).MapApiLite());
        });

        Assert.Equal(
            "Neemle.ApiLite: the authentication providers cannot start:\n- " + Unregistered(surface),
            Assert.IsType<InvalidOperationException>(refused).Message);
    }
}
