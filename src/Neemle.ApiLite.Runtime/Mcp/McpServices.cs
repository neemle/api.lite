using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Neemle.ApiLite;

internal static class McpServices
{
    internal static void Add(IServiceCollection services)
    {
        services.TryAddSingleton(provider => new McpBaseCatalogue(provider));
        services.TryAddSingleton<IMcpChangeSignal>(Signal);
        services.TryAddSingleton(Receiver);
        services.TryAddSingleton(provider => new McpDistributorSlot(provider));
        services.TryAddSingleton<IMcpToolRegistry>(Registry);
        services.TryAddSingleton<IMcpEventTypeRegistry>(EventTypes);
        services.TryAddSingleton<IMcpEventSource>(EventSource);
        services.TryAddSingleton<IMcpWebhookClient>(provider => new McpWebhookHttpClient(
            provider.GetRequiredService<ApiLiteOptions>().Mcp));
        services.TryAddSingleton<IMcpWebhookStore>(_ => new InMemoryMcpWebhookStore());
        services.TryAddSingleton(provider => new McpWebhookDelivery(provider, McpRandomSource.Default));
        services.AddHostedService(provider => new McpWebhookWorker(provider));
        services.TryAddSingleton(_ => new McpIndexCache());
        services.TryAddSingleton(provider => new McpStreamBudget(
            provider.GetRequiredService<ApiLiteOptions>().Mcp.MaxStreams));
        services.TryAddSingleton(_ => new McpSignalStatus());
        services.TryAddSingleton(_ => new McpEventStreams());
        services.TryAddSingleton(Listeners);
        services.AddHostedService(provider => new McpDistributionStart(provider));
        services.TryAddSingleton(_ => new McpModernMethodTable(new Dictionary<string, McpModernHandler>(StringComparer.Ordinal)
        {
            ["server/discover"] = McpServerDiscover.HandleAsync,
            ["tools/list"] = McpModernToolsList.HandleAsync,
            ["tools/call"] = McpModernToolsCall.HandleAsync,
            [McpSubscriptionsListen.Method] = McpSubscriptionsListen.HandleAsync,
            [McpEventsList.Method] = McpEventsGate.Guard(McpEventsList.HandleAsync),
            [McpEventsPoll.Method] = McpEventsGate.Guard(McpEventsPoll.HandleAsync),
            [McpEventsStream.Method] = McpEventsGate.Guard(McpEventsStream.HandleAsync),
            [McpEventsSubscribe.Method] = McpEventsGate.Guard(McpEventsSubscribe.HandleAsync),
            [McpEventsUnsubscribe.Method] = McpEventsGate.Guard(McpEventsUnsubscribe.HandleAsync),
        }));
    }

    private static IMcpChangeSignal Signal(IServiceProvider provider)
    {
        var registered = provider.GetRequiredService<IServiceProviderIsService>();
        Action<McpSignalKind, Guid>? remote = registered.IsService(typeof(IMcpSignalDistributor))
            ? (kind, origin) => provider.GetRequiredService<McpDistributorSlot>().Value.PublishRemote(kind, origin)
            : null;
        return new InMemoryMcpChangeSignal(remote, McpInstanceIdSource.Shared);
    }

    private static McpListenRegistry Listeners(IServiceProvider provider)
    {
        var registry = new McpListenRegistry(
            provider.GetService<IHostApplicationLifetime>()?.ApplicationStopping ?? default);
        if (provider.GetService<IMcpChangeSignal>() is { } signal)
            registry.Attach(
                signal, provider.GetRequiredService<McpSignalStatus>(),
                provider.GetRequiredService<ApiLiteOptions>().Mcp.TimeProvider);
        return registry;
    }

    private static McpSignalReceiver Receiver(IServiceProvider provider)
    {
        var signal = provider.GetRequiredService<IMcpChangeSignal>();
        return new McpSignalReceiver(signal as InMemoryMcpChangeSignal ?? throw new InvalidOperationException(
            $"Neemle.ApiLite: McpSignalReceiver needs the in-process signal; IMcpChangeSignal is {signal.GetType()}"));
    }

    private static InMemoryMcpEventTypeRegistry EventTypes(IServiceProvider provider) => new(
        () => provider.GetRequiredService<ApiLiteOptions>().Mcp.EventDelivery, provider.GetService<IMcpChangeSignal>());

    private static InMemoryMcpEventSource EventSource(IServiceProvider provider) =>
        new(provider.GetRequiredService<ApiLiteOptions>().Mcp);

    private static InMemoryMcpToolRegistry Registry(IServiceProvider provider)
    {
        var catalogue = provider.GetRequiredService<McpBaseCatalogue>();
        bool Authorizer() => provider.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IAuthorizer));
        return provider.GetService<IMcpChangeSignal>() is { } signal
            ? new InMemoryMcpToolRegistry(catalogue.Read, Authorizer, signal)
            : new InMemoryMcpToolRegistry(catalogue.Read, Authorizer);
    }
}
