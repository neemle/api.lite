using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal sealed class DistributionInstance : IDisposable
{
    internal const McpSignalKind Marker = (McpSignalKind)99;

    internal static readonly TimeSpan Detector = TimeSpan.FromSeconds(10);

    private readonly Channel<McpSignalKind> heard = Channel.CreateUnbounded<McpSignalKind>();

    private readonly ServiceProvider services;

    private readonly IDisposable listening;

    internal DistributionInstance(Action<IServiceCollection>? before = null, Action<IServiceCollection>? after = null)
    {
        var collection = new ServiceCollection().AddLogging();
        before?.Invoke(collection);
        collection.AddApiLite(options => options.Mcp.Eras = McpEras.Both);
        after?.Invoke(collection);
        services = collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        services.GetRequiredService<McpBaseCatalogue>().Bind(LegacyPinHost.Registration);
        listening = Signal.Subscribe(kind => heard.Writer.TryWrite(kind));
    }

    internal InMemoryMcpChangeSignal Signal => (InMemoryMcpChangeSignal)Services.GetRequiredService<IMcpChangeSignal>();

    internal McpSignalReceiver Receiver => Services.GetRequiredService<McpSignalReceiver>();

    internal IMcpToolRegistry Tools => Services.GetRequiredService<IMcpToolRegistry>();

    internal IServiceProvider Services => services;

    internal static DistributionInstance With(IMcpSignalDistributor distributor) =>
        new(after: collection => collection.AddSingleton(distributor));

    internal async Task<McpSignalKind> NextAsync()
    {
        using var detector = new CancellationTokenSource(Detector);
        return await heard.Reader.ReadAsync(detector.Token);
    }

    internal async Task<List<McpSignalKind>> HeardUntilMarkerAsync()
    {
        var kinds = new List<McpSignalKind>();
        while (await NextAsync() is var kind && kind != Marker) kinds.Add(kind);
        return kinds;
    }

    public void Dispose()
    {
        listening.Dispose();
        services.Dispose();
    }
}
