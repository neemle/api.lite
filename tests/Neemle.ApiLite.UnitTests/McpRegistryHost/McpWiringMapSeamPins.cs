using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpWiringMapSeamPins : LegacyWirePinsBase
{
    private LoopbackMcpHost? host;

    protected override async Task<Uri> StartHostAsync()
    {
        var options = new ApiLiteOptions();
        LegacyPinHost.Configure(options);
        host = await LoopbackMcpHost.StartAsync(
            services => services.AddApiLite(),
            routes => McpEndpoint.Map(routes, LegacyPinHost.Registration, options));
        return host.BaseAddress;
    }

    protected override async Task StopHostAsync()
    {
        if (host is not null) await host.DisposeAsync();
    }
}
