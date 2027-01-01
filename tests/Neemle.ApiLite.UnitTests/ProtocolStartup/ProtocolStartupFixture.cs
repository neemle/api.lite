using System.Reflection;
using Neemle.ApiLite.Tests.AuthFixtures;

namespace Neemle.ApiLite.Tests;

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

    internal static string? StartRefusal(ProviderHarness.Routes routes, params ApiLiteProtocolModule[] protocols) =>
        StartRefusal(routes, ProviderHarness.Module("RestAsm"), protocols);

    internal static string? StartRefusal(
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
