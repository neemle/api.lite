using Xunit;
using static Neemle.ApiLite.Tests.ProtocolStartupFixture;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

// APIL-241 AC2 (APIL-144 AC10, UC-061 S6 and S7): a missing service of a marked action and a path two registrations
// claim stop start-up. AC6: a host with no protocol keeps the REST and MCP texts, byte for byte.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProtocolServiceAndPathTests
{
    private static readonly ApiLiteRequirement Authorizer = new(typeof(IAuthorizer), "Orders.Get");

    private static string NeedsAuthorizer(string by) =>
        $"- Neemle.ApiLite.IAuthorizer, needed by {by}. Register an implementation, for example "
        + "builder.Services.AddSingleton<Neemle.ApiLite.IAuthorizer, YourImplementation>()";

    [Theory(DisplayName = "[APIL-241 AC2] a missing service of a marked action stops start-up with REST's message")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public void A_missing_service_stops_start_up(AuthSurface surface)
    {
        var refused = Start(Build(_ => { }), Module(surface, "ProtocolAsm", [Authorizer]));

        Assert.Equal(Missing + NeedsAuthorizer("ProtocolAsm: Orders.Get"), refused);
    }

    [Fact(DisplayName = "[APIL-241 AC2] a service REST and a protocol need is named once, with both sites")]
    public void A_service_both_need_is_named_once()
    {
        var refused = Start(
            Build(_ => { }), ProviderHarness.Module("RestAsm", Authorizer),
            Module(AuthSurface.Grpc, "ProtocolAsm", [Authorizer]));

        Assert.Equal(Missing + NeedsAuthorizer("RestAsm: Orders.Get; ProtocolAsm: Orders.Get"), refused);
    }

    [Fact(DisplayName = "[APIL-241 AC2] a registered service lets the protocol start")]
    public void A_registered_service_starts() =>
        Assert.Null(Start(
            Build(_ => { }, typeof(IAuthorizer)), Module(AuthSurface.Grpc, "ProtocolAsm", [Authorizer])));

    [Fact(DisplayName = "[APIL-241 AC6] a host with no protocol reads the REST and MCP lines as before")]
    public void Rest_and_mcp_texts_are_unchanged()
    {
        var missing = ApiLiteExtensions.Missing(
            new Registered(), [ProviderHarness.Module("RestAsm", Protected("C.Act"))],
            [Host("McpAsm", Protected("C.Tool"))], new ApiLiteAuthOptions());

        Assert.Equal(
            [
                "- Neemle.ApiLite.IAuthenticator, needed by RestAsm: C.Act; McpAsm: C.Tool. Register an "
                    + "implementation, for example builder.Services.AddSingleton<Neemle.ApiLite.IAuthenticator, "
                    + "YourImplementation>(), or add an IAuthenticationProvider with options.Auth.Rest.Use(provider) "
                    + "or options.Auth.Mcp.Use(provider)",
            ],
            missing);
    }

    [Fact(DisplayName = "[APIL-241 AC2] two registrations on one path stop start-up naming both, in assembly order")]
    public void Two_registrations_on_one_path_stop_start_up()
    {
        var refused = Start(
            Build(_ => { }),
            Module(AuthSurface.Grpc, "AsmB", paths: ["/shop.Orders"]),
            Module(AuthSurface.Grpc, "AsmA", paths: ["/shop.Orders"]));

        Assert.Equal(Clash + "- /shop.Orders, claimed by Grpc of AsmA and Grpc of AsmB", refused);
    }

    [Fact(DisplayName = "[APIL-241 AC2] two protocols of one assembly on one path stop start-up")]
    public void Two_protocols_on_one_path_stop_start_up()
    {
        var refused = Start(
            Build(_ => { }),
            Module(AuthSurface.Soap, "AsmA", paths: ["/wire"]), Module(AuthSurface.Grpc, "AsmA", paths: ["/wire"]));

        Assert.Equal(Clash + "- /wire, claimed by Grpc of AsmA and Soap of AsmA", refused);
    }

    [Fact(DisplayName = "[APIL-241 AC2] paths that routing reads as one clash, and every clashing path has its line")]
    public void Case_and_slashes_do_not_tell_paths_apart()
    {
        var refused = Start(
            Build(_ => { }),
            Module(AuthSurface.Soap, "AsmA", paths: ["/soap/Orders", "/soap/Items"]),
            Module(AuthSurface.Soap, "AsmB", paths: ["soap/orders/", "/SOAP/items"]));

        Assert.Equal(
            Clash + "- /soap/Orders, claimed by Soap of AsmA and Soap of AsmB\n"
            + "- /soap/Items, claimed by Soap of AsmA and Soap of AsmB",
            refused);
    }

    [Fact(DisplayName = "[APIL-241 AC2] the claimed paths follow the host's options")]
    public void The_paths_follow_the_options()
    {
        var moved = new ApiLiteProtocolModule
        {
            Assembly = "AsmA", Surface = AuthSurface.Soap, Enabled = _ => true,
            Paths = options => [options.Soap.Path], Map = _ => { }, Requires = [],
        };

        var refused = Start(
            Build(options => options.Soap.Path = "/wire"), moved,
            Module(AuthSurface.Grpc, "AsmB", paths: ["/wire"]));

        Assert.Equal(Clash + "- /wire, claimed by Soap of AsmA and Grpc of AsmB", refused);
    }

    [Fact(DisplayName = "[APIL-241 AC2] one registration that names its path twice is no clash, nor are two paths")]
    public void One_registration_may_name_its_path_twice() =>
        Assert.Null(Start(
            Build(_ => { }),
            Module(AuthSurface.Soap, "AsmA", paths: ["/soap/Orders", "/soap/orders/"]),
            Module(AuthSurface.Grpc, "AsmA", paths: ["/shop.Orders"])));
}
