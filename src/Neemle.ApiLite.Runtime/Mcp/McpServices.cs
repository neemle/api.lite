using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Neemle.ApiLite;

internal static class McpServices
{
    internal static void Add(IServiceCollection services)
    {
        services.TryAddSingleton(provider => new McpBaseCatalogue(provider));
        // TryAdd: a signal the host registered (a distribution adapter, say) is the one the registry publishes to.
        services.TryAddSingleton<IMcpChangeSignal>(_ => new InMemoryMcpChangeSignal());
        services.TryAddSingleton<IMcpToolRegistry>(Registry);
        services.TryAddSingleton(_ => new McpIndexCache());
        services.TryAddSingleton(provider => new McpStreamBudget(
            provider.GetRequiredService<ApiLiteOptions>().Mcp.MaxStreams));
        services.TryAddSingleton(provider => new McpListenRegistry(
            provider.GetService<IHostApplicationLifetime>()?.ApplicationStopping ?? default,
            provider.GetService<IMcpChangeSignal>()));
        services.TryAddSingleton(_ => new McpModernMethodTable(new Dictionary<string, McpModernHandler>(StringComparer.Ordinal)
        {
            ["server/discover"] = McpServerDiscover.HandleAsync,
            ["tools/list"] = McpModernToolsList.HandleAsync,
            ["tools/call"] = McpModernToolsCall.HandleAsync,
            [McpSubscriptionsListen.Method] = McpSubscriptionsListen.HandleAsync,
        }));
    }

    private static InMemoryMcpToolRegistry Registry(IServiceProvider provider)
    {
        var catalogue = provider.GetRequiredService<McpBaseCatalogue>();
        bool Authorizer() => provider.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IAuthorizer));
        return provider.GetService<IMcpChangeSignal>() is { } signal
            ? new InMemoryMcpToolRegistry(catalogue.Read, Authorizer, signal)
            : new InMemoryMcpToolRegistry(catalogue.Read, Authorizer);
    }
}
