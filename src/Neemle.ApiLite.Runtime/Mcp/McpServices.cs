using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Neemle.ApiLite;

internal static class McpServices
{
    internal static void Add(IServiceCollection services)
    {
        services.TryAddSingleton(provider => new McpBaseCatalogue(provider));
        // TryAdd: a signal the host registered is the one the registry publishes to.
        services.TryAddSingleton<IMcpChangeSignal>(Signal);
        services.TryAddSingleton(Receiver);
        services.TryAddSingleton<IMcpToolRegistry>(Registry);
        services.TryAddSingleton(_ => new McpIndexCache());
        services.TryAddSingleton(provider => new McpStreamBudget(
            provider.GetRequiredService<ApiLiteOptions>().Mcp.MaxStreams));
        services.TryAddSingleton(provider => new McpListenRegistry(
            provider.GetService<IHostApplicationLifetime>()?.ApplicationStopping ?? default,
            provider.GetService<IMcpChangeSignal>(),
            provider.GetService<ILogger<McpListenRegistry>>()));
        services.TryAddSingleton(_ => new McpModernMethodTable(new Dictionary<string, McpModernHandler>(StringComparer.Ordinal)
        {
            ["server/discover"] = McpServerDiscover.HandleAsync,
            ["tools/list"] = McpModernToolsList.HandleAsync,
            ["tools/call"] = McpModernToolsCall.HandleAsync,
            [McpSubscriptionsListen.Method] = McpSubscriptionsListen.HandleAsync,
        }));
    }

    private static IMcpChangeSignal Signal(IServiceProvider provider)
    {
        var registered = provider.GetRequiredService<IServiceProviderIsService>();
        Action<McpSignalKind, Guid>? remote = registered.IsService(typeof(IMcpSignalDistributor))
            ? (kind, origin) => provider.GetRequiredService<IMcpSignalDistributor>().PublishRemote(kind, origin)
            : null;
        return new InMemoryMcpChangeSignal(remote, McpRandomSource.Default);
    }

    private static McpSignalReceiver Receiver(IServiceProvider provider)
    {
        var signal = provider.GetRequiredService<IMcpChangeSignal>();
        return new McpSignalReceiver(signal as InMemoryMcpChangeSignal ?? throw new InvalidOperationException(
            $"Neemle.ApiLite: McpSignalReceiver needs the in-process signal; IMcpChangeSignal is {signal.GetType()}"));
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
