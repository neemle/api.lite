using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal static class EraPinHosts
{
    internal static Task<LoopbackMcpHost> MapApiLiteAsync(McpEras? eras) =>
        LoopbackMcpHost.StartAsync(
            services => services.AddApiLite(options =>
            {
                LegacyPinHost.Configure(options);
                if (eras is { } chosen) options.Mcp.Eras = chosen;
            }),
            routes => LegacyPinRegistry.MapIsolated(routes));

    internal static Task<LoopbackMcpHost> SeamAsync(McpEras? eras, EraRig? rig = null)
    {
        var options = new ApiLiteOptions();
        LegacyPinHost.Configure(options);
        if (eras is { } chosen) options.Mcp.Eras = chosen;
        return LoopbackMcpHost.StartAsync(
            services =>
            {
                if (rig is not null) services.AddSingleton(rig.Methods);
                services.AddApiLite();
            },
            routes => McpEndpoint.Map(routes, LegacyPinHost.Registration, options));
    }
}

internal sealed class EraPinHostLease
{
    private LoopbackMcpHost? host;

    internal async Task<Uri> StartAsync(Task<LoopbackMcpHost> starting)
    {
        host = await starting;
        return host.BaseAddress;
    }

    internal async Task StopAsync()
    {
        if (host is not null) await host.DisposeAsync();
    }
}
