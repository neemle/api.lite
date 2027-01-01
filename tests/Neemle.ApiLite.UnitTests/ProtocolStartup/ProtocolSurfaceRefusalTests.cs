using Xunit;
using static Neemle.ApiLite.Tests.ProtocolStartupFixture;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

// APIL-241 AC1 (threat T1 of APIL-223): a protected protocol surface with no provider stops start-up. Auth.X.None() is
// refused by AuthStartup.Refusals and an unconfigured surface by ApiLiteExtensions.Missing, so each feed is held.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProtocolSurfaceRefusalTests
{
    private const string Unregistered =
        "- Neemle.ApiLite.IAuthenticator, needed by ProtocolAsm: Orders.Get. Register an implementation, for example "
        + "builder.Services.AddSingleton<Neemle.ApiLite.IAuthenticator, YourImplementation>(), or add an "
        + "IAuthenticationProvider with options.Auth.";

    private static ApiLiteProtocolModule Guarded(AuthSurface surface) =>
        Module(surface, "ProtocolAsm", [Protected("Orders.Get")]);

    [Theory(DisplayName = "[SEC][APIL-241 AC1] a protected surface with no provider and no authenticator stops "
        + "start-up, naming the surface")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void A_protected_surface_with_no_provider_stops_start_up(AuthSurface surface) =>
        Assert.Equal(Missing + Unregistered + surface + ".Use(provider)", Start(Build(_ => { }), Guarded(surface)));

    [Theory(DisplayName = "[SEC][APIL-241 AC1] a protected surface set to None() stops start-up")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void A_protected_surface_set_to_none_stops_start_up(AuthSurface surface) =>
        Assert.Equal(
            Cannot + $"- Auth.{surface} has no provider but 1 protected actions need a caller: Orders.Get.",
            Start(Build(options => options.Auth.On(surface).None()), Guarded(surface)));

    [Theory(DisplayName = "[SEC][APIL-241 AC1] with REST configured a registered authenticator does not serve the "
        + "protocol surface, and start-up stops")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void A_declined_authenticator_stops_start_up(AuthSurface surface) =>
        Assert.Equal(
            Missing + "- Neemle.ApiLite.IAuthenticator, needed by ProtocolAsm: Orders.Get. It is registered, but a "
            + "registered IAuthenticator serves a surface only while no surface is configured, and "
            + $"Auth.{surface} is not. Call options.Auth.{surface}.UseRegisteredAuthenticator() to use it there, or "
            + $"add an IAuthenticationProvider with options.Auth.{surface}.Use(provider)",
            Start(
                Build(options => options.Auth.Rest.Use(new StubProvider("r")), typeof(IAuthenticator)),
                Guarded(surface)));

    [Theory(DisplayName = "[SEC][APIL-241 AC1] a provider on another protocol surface does not serve this one")]
    [InlineData(AuthSurface.Grpc, AuthSurface.Soap)]
    [InlineData(AuthSurface.Soap, AuthSurface.WebSocket)]
    [InlineData(AuthSurface.WebSocket, AuthSurface.Grpc)]
    public void Another_surfaces_provider_does_not_serve(AuthSurface surface, AuthSurface other) =>
        Assert.Equal(
            Missing + Unregistered + surface + ".Use(provider)",
            Start(Build(options => options.Auth.On(other).Use(new StubProvider("o"))), Guarded(surface)));

    [Theory(DisplayName = "[APIL-241 AC1] a protected surface with a provider starts")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void A_surface_with_a_provider_starts(AuthSurface surface) =>
        Assert.Null(Start(Build(options => options.Auth.On(surface).Use(new StubProvider("p"))), Guarded(surface)));

    [Theory(DisplayName = "[APIL-241 AC1] a host with its own authenticator and no Auth configuration starts, and the "
        + "mapping holds that authenticator as the surface's provider")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void The_legacy_host_starts(AuthSurface surface)
    {
        string[] providers = [];
        var module = Module(
            surface, "ProtocolAsm", [Protected("Orders.Get")],
            map: mapping => providers = [.. mapping.Authentication.On(surface).Providers.Select(p => p.Name)]);

        Assert.Null(Start(Build(_ => { }, typeof(IAuthenticator)), module));

        Assert.Equal(["bearer"], providers);
    }

    [Theory(DisplayName = "[SEC][APIL-241 AC1] an [Authorize(Scheme)] list of a protocol action is checked against its "
        + "surface")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void A_scheme_list_is_checked_on_the_surface(AuthSurface surface)
    {
        var restricted = new ApiLiteRequirement(typeof(IAuthenticator), "Orders.Get") { Schemes = "nope" };
        var site = $"- Auth.{surface}: Orders.Get declares [Authorize(Scheme = \"nope\")]; ";

        var refused = Start(
            Build(options => options.Auth.Use(new StubProvider("a"))),
            Module(surface, "ProtocolAsm", [restricted]));

        Assert.Equal(
            Cannot + site + "'nope' is a provider of no surface.\n"
            + site + $"none of these names is a provider of Auth.{surface}.",
            refused);
    }

    [Theory(DisplayName = "[SEC][APIL-241 AC1] a scheme only another surface provides does not serve a protocol "
        + "action")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void A_scheme_of_another_surface_does_not_serve(AuthSurface surface)
    {
        var restricted = new ApiLiteRequirement(typeof(IAuthenticator), "Orders.Get") { Schemes = "r" };
        var routes = Build(options =>
        {
            options.Auth.Rest.Use(new StubProvider("r"));
            options.Auth.On(surface).Use(new StubProvider("p"));
        });

        var refused = Start(routes, Module(surface, "ProtocolAsm", [restricted]));

        Assert.Equal(
            Cannot + $"- Auth.{surface}: Orders.Get declares [Authorize(Scheme = \"r\")]; "
            + $"none of these names is a provider of Auth.{surface}.",
            refused);
    }
}
