using System.Reflection;
using Neemle.ApiLite.Tests.AuthFixtures;

namespace Neemle.ApiLite.Tests;

// APIL-241: what the protocol start-up tests share. The registry keeps protocol modules in a list of their own, which
// RegistryAlone does not know, so ProtocolsAlone empties and restores it inside RegistryAlone's lock.
internal static class ProtocolStartupFixture
{
    internal const string Cannot = "Neemle.ApiLite: the authentication providers cannot start:\n";

    internal const string Missing =
        "Neemle.ApiLite: the generated API needs services that are not registered, and none has a default:\n";

    internal const string Clash = "Neemle.ApiLite: two registrations claim one path:\n";

    internal static ApiLiteProtocolModule Module(
        AuthSurface surface, string assembly, ApiLiteRequirement[]? needs = null, string[]? paths = null,
        Action<ProtocolMapping>? map = null) => new()
    {
        Assembly = assembly,
        Surface = surface,
        // A generated module reads its own protocol's switch; WebSocket has no options yet.
        Enabled = options => surface switch
        {
            AuthSurface.Grpc => options.Grpc.Enabled,
            AuthSurface.Soap => options.Soap.Enabled,
            _ => true,
        },
        Paths = _ => paths ?? [$"/{assembly}/{surface}"],
        Map = map ?? (_ => { }),
        Requires = needs ?? [],
    };

    internal static void ProtocolsAlone(Action action) => RegistryAlone.Run(() =>
    {
        var registered = (List<ApiLiteProtocolModule>)typeof(ApiLiteRegistry)
            .GetField("protocolModules", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var saved = registered.ToArray();
        registered.Clear();
        try
        {
            action();
        }
        finally
        {
            registered.Clear();
            registered.AddRange(saved);
        }
    });

    // Maps a host with one REST module that needs nothing and these protocol modules. The answer is what start-up
    // refused with, null when it started.
    internal static string? Start(ProviderHarness.Routes routes, params ApiLiteProtocolModule[] protocols) =>
        Start(routes, ProviderHarness.Module("RestAsm"), protocols);

    internal static string? Start(
        ProviderHarness.Routes routes, ApiLiteModule rest, params ApiLiteProtocolModule[] protocols)
    {
        string? refused = null;
        ProtocolsAlone(() =>
        {
            ApiLiteRegistry.Register(rest);
            foreach (var protocol in protocols) ApiLiteRegistry.RegisterProtocol(protocol);
            try
            {
                routes.MapApiLite();
            }
            catch (InvalidOperationException stopped)
            {
                refused = stopped.Message;
            }
        });
        return refused;
    }

    internal static string[] Paths(ProviderHarness.Routes routes) =>
    [
        .. routes.DataSources.SelectMany(source => source.Endpoints)
            .OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText!).Order(StringComparer.Ordinal),
    ];
}
