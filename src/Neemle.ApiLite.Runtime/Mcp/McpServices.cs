using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Neemle.ApiLite;

internal static class McpServices
{
    internal static void Add(IServiceCollection services)
    {
        services.TryAddSingleton(provider => new McpBaseCatalogue(provider));
        // TryAdd: a signal the host registered (a distribution adapter, say) is the one the registry publishes to.
        services.TryAddSingleton<IMcpChangeSignal>(_ => new InMemoryMcpChangeSignal());
        services.TryAddSingleton<IMcpToolRegistry>(provider => new InMemoryMcpToolRegistry(
            provider.GetRequiredService<McpBaseCatalogue>().Read,
            () => provider.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IAuthorizer)),
            provider.GetRequiredService<IMcpChangeSignal>()));
        services.TryAddSingleton(_ => new McpIndexCache());
        services.TryAddSingleton(_ => new McpModernMethodTable(new Dictionary<string, McpModernHandler>(StringComparer.Ordinal)
        {
            ["tools/call"] = McpModernToolsCall.HandleAsync,
        }));
    }
}
