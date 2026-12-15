using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Neemle.ApiLite;

internal sealed class McpDistributionStart(IServiceProvider services) : IHostedLifecycleService
{
    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        if (services.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IMcpSignalDistributor)))
            Build();
        return Task.CompletedTask;
    }

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void Build()
    {
        var signal = services.GetService<IMcpChangeSignal>();
        if (signal is not InMemoryMcpChangeSignal { Distributes: true })
            throw new InvalidOperationException(
                "Neemle.ApiLite: an IMcpSignalDistributor is registered but would never be called, because "
                + $"IMcpChangeSignal is not the one AddApiLite registers ({signal?.GetType().FullName ?? "none"}); "
                + "remove one of the two registrations");
        _ = services.GetRequiredService<McpDistributorSlot>().Value;
    }
}
