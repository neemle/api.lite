using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class MapApiLiteWirePins : LegacyWirePinsBase
{
    private LoopbackMcpHost? host;

    protected override async Task<Uri> StartHostAsync()
    {
        host = await LoopbackMcpHost.StartAsync(
            services => services.AddApiLite(LegacyPinHost.Configure),
            routes => LegacyPinRegistry.MapIsolated(routes));
        return host.BaseAddress;
    }

    protected override async Task StopHostAsync()
    {
        if (host is not null) await host.DisposeAsync();
    }
}
