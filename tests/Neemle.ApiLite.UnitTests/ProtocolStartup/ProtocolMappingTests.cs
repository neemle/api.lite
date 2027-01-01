using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.ProtocolStartupFixture;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

// APIL-241 AC3 and AC4: a disabled protocol is asked for nothing; an enabled one maps through the response-header
// surface with the host's options and providers.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProtocolMappingTests
{
    // Every member but the switch throws or refuses: a protocol that is off must not be asked for any of them.
    private static ApiLiteProtocolModule Off(AuthSurface surface) => new()
    {
        Assembly = "ProtocolAsm",
        Surface = surface,
        Enabled = options => surface == AuthSurface.Grpc ? options.Grpc.Enabled : options.Soap.Enabled,
        Paths = _ => throw new InvalidOperationException("a disabled protocol was asked for its paths"),
        Map = _ => throw new InvalidOperationException("a disabled protocol was mapped"),
        Requires = [Protected("Orders.Get"), new(typeof(IAuthorizer), "Orders.Get")],
    };

    private static void SwitchOff(ApiLiteOptions options)
    {
        options.Grpc.Enabled = false;
        options.Soap.Enabled = false;
        options.Auth.Grpc.None();
        options.Auth.Soap.None();
    }

    [Theory(DisplayName = "[SEC][APIL-241 AC3] a disabled protocol has no route, contract route, requirement, path or "
        + "surface check")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    public void A_disabled_protocol_is_asked_for_nothing(AuthSurface surface)
    {
        var routes = Build(SwitchOff);

        Assert.Null(Start(routes, Off(surface)));

        Assert.Equal(["/openapi.json"], ProtocolStartupFixture.Paths(routes));
    }

    [Fact(DisplayName = "[APIL-241 AC3] switching one protocol off leaves the others mapped")]
    public void The_other_protocols_stay()
    {
        var routes = Build(options => options.Grpc.Enabled = false);

        var refused = Start(
            routes, Off(AuthSurface.Grpc),
            Module(AuthSurface.Soap, "ProtocolAsm", map: m => m.Endpoints.MapPost("/soap/Orders", () => "")));

        Assert.Null(refused);
        Assert.Equal(["/openapi.json", "/soap/Orders"], ProtocolStartupFixture.Paths(routes));
    }

    [Fact(DisplayName = "[APIL-241] each module is mapped with the host's options and their providers")]
    public void The_mapping_holds_the_options_and_the_providers()
    {
        var seen = new List<ProtocolMapping>();
        var routes = Build(_ => { });

        Start(
            routes,
            Module(AuthSurface.Grpc, "ProtocolAsm", map: seen.Add),
            Module(AuthSurface.Soap, "ProtocolAsm", map: seen.Add));

        var options = routes.ServiceProvider.GetRequiredService<ApiLiteOptions>();
        Assert.Equal(2, seen.Count);
        Assert.All(seen, mapping => Assert.Same(options, mapping.Options));
        Assert.All(seen, mapping => Assert.Same(options.Auth, mapping.Authentication));
        Assert.All(seen, mapping => Assert.Same(routes, mapping.Endpoints));
    }

    [Fact(DisplayName = "[APIL-241] a module replaces the one of the same assembly and surface, and no other")]
    public void The_registry_keeps_one_per_assembly_and_surface() => ProtocolsAlone(() =>
    {
        var last = Module(AuthSurface.Grpc, "AsmA");
        var soap = Module(AuthSurface.Soap, "AsmA");
        var other = Module(AuthSurface.Grpc, "AsmB");

        ApiLiteRegistry.RegisterProtocol(Module(AuthSurface.Grpc, "AsmA"));
        ApiLiteRegistry.RegisterProtocol(soap);
        ApiLiteRegistry.RegisterProtocol(other);
        ApiLiteRegistry.RegisterProtocol(last);

        Assert.Equal([soap, other, last], ApiLiteRegistry.ProtocolModules);
    });

    private static async Task<LoopbackMcpHost> Serve() => await LoopbackMcpHost.StartAsync(
        services => services.AddApiLite(options => options.ResponseHeaders["X-Host-Tag"] = "a"),
        app =>
        {
            ProtocolsAlone(() =>
            {
                ApiLiteRegistry.Register(ProviderHarness.Module("RestAsm"));
                ApiLiteRegistry.RegisterProtocol(Module(AuthSurface.Grpc, "ProtocolAsm", map: mapping =>
                {
                    mapping.Endpoints.MapPost("/shop.Orders/Get", () => "answer");
                    mapping.Endpoints.MapGet("/shop.Orders.proto", () => "contract");
                }));
                app.MapApiLite();
            });
            app.MapGet("/host-mapped", () => "own");
        });

    [Theory(DisplayName = "[SEC][APIL-241 AC4] a protocol's route and contract route carry the configured headers, "
        + "and a route of the host does not")]
    [InlineData("POST", "/shop.Orders/Get", "answer", true)]
    [InlineData("GET", "/shop.Orders.proto", "contract", true)]
    [InlineData("GET", "/host-mapped", "own", false)]
    public async Task The_protocol_routes_carry_the_headers(string method, string path, string body, bool carried)
    {
        await using var host = await Serve();
        using var client = host.Client(100);

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(body, await response.Content.ReadAsStringAsync());
        Assert.Equal(carried, response.Headers.TryGetValues("X-Host-Tag", out var values));
        Assert.Equal(carried ? "a" : "", string.Join(",", values ?? []));
    }
}
