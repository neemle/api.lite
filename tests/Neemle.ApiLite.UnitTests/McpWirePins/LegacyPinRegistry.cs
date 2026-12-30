using Microsoft.AspNetCore.Routing;
using Neemle.ApiLite.Tests.AuthFixtures;

namespace Neemle.ApiLite.Tests;

internal static class LegacyPinRegistry
{
    internal static void MapIsolated(IEndpointRouteBuilder routes) => RegistryAlone.Run(() =>
    {
        ApiLiteRegistry.RegisterMcpHost(LegacyPinHost.Registration);
        routes.MapApiLite();
    });
}
