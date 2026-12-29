using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SurfaceListTests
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

    [Fact(DisplayName = "[UC-029] [APIL-223 AC1] the surfaces are Rest and Mcp with their numbers, then Grpc, Soap and WebSocket")]
    public void The_surfaces_and_their_numbers()
    {
        (string, int)[] expected = [("Rest", 1), ("Mcp", 2), ("Grpc", 3), ("Soap", 4), ("WebSocket", 5)];

        Assert.Equal(expected, Enum.GetValues<AuthSurface>().Select(s => (s.ToString(), (int)s)).ToArray());
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-223 AC2] On(surface) returns the providers of exactly that surface")]
    [InlineData(AuthSurface.Rest)]
    [InlineData(AuthSurface.Mcp)]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void On_returns_the_surface_asked_for(AuthSurface surface)
    {
        var auth = new ApiLiteAuthOptions();
        var own = new StubProvider("own");
        Property(auth, surface).Use(own);

        Assert.Same(Property(auth, surface), auth.On(surface));
        foreach (var other in Enum.GetValues<AuthSurface>())
        {
            IAuthenticationProvider[] expected = other == surface ? [own] : [];
            Assert.Equal(expected, auth.On(other).Providers);
        }
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-223 AC2] a value that names no surface throws and answers no providers")]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(6)]
    [InlineData(99)]
    public void On_refuses_an_undefined_value(int value)
    {
        var auth = new ApiLiteAuthOptions();
        auth.Mcp.Use(new StubProvider("m"));

        var thrown = Assert.Throws<ArgumentOutOfRangeException>(() => auth.On((AuthSurface)value));

        Assert.Equal("surface", thrown.ParamName);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-223 AC3] Auth.Use registers the provider, with its marker, on every surface")]
    public void Use_registers_on_every_surface()
    {
        var auth = new ApiLiteAuthOptions();
        var shared = new StubProvider("shared");

        auth.Use(shared, o => o.AsResourceServer());

        foreach (var surface in Enum.GetValues<AuthSurface>())
        {
            var registered = Assert.Single(Property(auth, surface).Entries);
            Assert.Same(shared, registered.Provider);
            Assert.True(registered.IsResourceServer);
            Assert.Equal(AuthSurfaceState.Configured, Property(auth, surface).State);
        }
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-223 AC3] Auth.Use after one surface was set to None() is refused and changes no surface")]
    [InlineData(AuthSurface.Rest)]
    [InlineData(AuthSurface.Mcp)]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void Use_after_none_changes_no_surface(AuthSurface none)
    {
        var auth = new ApiLiteAuthOptions();
        Property(auth, none).None();

        var thrown = Assert.Throws<InvalidOperationException>(() => auth.Use(new StubProvider("a")));

        Assert.Equal($"Auth.{none} was set to None(); it takes no provider.", thrown.Message);
        Assert.All(Enum.GetValues<AuthSurface>(), surface => Assert.Empty(Property(auth, surface).Providers));
    }

    [Theory(DisplayName = "[SEC][UC-034] [APIL-223 AC3] once any one surface is configured, the legacy rule applies to none")]
    [InlineData(AuthSurface.Rest, true)]
    [InlineData(AuthSurface.Mcp, true)]
    [InlineData(AuthSurface.Grpc, true)]
    [InlineData(AuthSurface.Soap, true)]
    [InlineData(AuthSurface.WebSocket, true)]
    [InlineData(AuthSurface.Grpc, false)]
    [InlineData(AuthSurface.Soap, false)]
    [InlineData(AuthSurface.WebSocket, false)]
    public void One_configured_surface_ends_the_legacy_rule(AuthSurface configured, bool use)
    {
        var auth = new ApiLiteAuthOptions();
        if (use) Property(auth, configured).Use(new StubProvider("a"));
        else Property(auth, configured).None();

        Assert.False(auth.LegacyApplies);
        foreach (var other in Enum.GetValues<AuthSurface>().Where(s => s != configured))
        {
            Assert.Empty(Property(auth, other).Providers);
        }
    }

    [Theory(DisplayName = "[SEC][UC-034] [APIL-223 AC3] a REST action does not inherit the registered authenticator "
        + "once a new surface is configured")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void A_new_surface_takes_the_legacy_authenticator_from_rest(AuthSurface configured)
    {
        var auth = new ApiLiteAuthOptions();
        Property(auth, configured).Use(new StubProvider("a"));

        var missing = ApiLiteExtensions.Missing(
            new Registered(typeof(IAuthenticator)), [Module("asm", Protected("Things.Read"))], [], auth);

        Assert.Contains("only while no surface is configured, and Auth.Rest is not.", Assert.Single(missing), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-034] [APIL-223 AC3] with nothing configured the legacy authenticator is \"bearer\" on every "
        + "surface, and none becomes configured")]
    public void The_legacy_authenticator_serves_every_surface()
    {
        var auth = new ApiLiteAuthOptions();

        auth.SeedLegacy();

        Assert.True(auth.LegacyApplies);
        foreach (var surface in Enum.GetValues<AuthSurface>())
        {
            Assert.Equal(["bearer"], Property(auth, surface).Providers.Select(p => p.Name));
            Assert.Equal(AuthSurfaceState.NeverConfigured, Property(auth, surface).State);
            Assert.Empty(AuthStartup.Refusals(
                auth, asked => asked == surface ? [new(typeof(IAuthenticator), "C.Act") { Schemes = "bearer" }] : []));
        }
    }
}
