using System.Reflection;
using Microsoft.AspNetCore.Routing;

namespace Neemle.ApiLite.Tests;

internal static class LegacyPinRegistry
{
    internal static void MapIsolated(IEndpointRouteBuilder routes)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var registry = typeof(ApiLiteRegistry);
        var gate = (System.Threading.Lock)registry.GetField("Gate", flags)!.GetValue(null)!;
        var modules = (List<ApiLiteModule>)registry.GetField("modules", flags)!.GetValue(null)!;
        var hosts = (List<ApiLiteMcpHostRegistration>)registry.GetField("mcpHosts", flags)!.GetValue(null)!;
        lock (gate)
        {
            var savedModules = modules.ToArray();
            var savedHosts = hosts.ToArray();
            modules.Clear();
            hosts.Clear();
            try
            {
                ApiLiteRegistry.RegisterMcpHost(LegacyPinHost.Registration);
                routes.MapApiLite();
            }
            finally
            {
                modules.Clear();
                modules.AddRange(savedModules);
                hosts.Clear();
                hosts.AddRange(savedHosts);
            }
        }
    }
}
