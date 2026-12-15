using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class DistributorInstanceTests
{
    private const int Publishes = 10;

    private static ServiceProvider Transient(Func<IMcpSignalDistributor> build)
    {
        var services = new ServiceCollection().AddLogging().AddApiLite();
        services.AddTransient(_ => build());
        return services.BuildServiceProvider();
    }

    private static async Task PublishAsync(IServiceProvider provider, SemaphoreSlim sent)
    {
        provider.GetRequiredService<IMcpChangeSignal>().Publish(McpSignalKind.ToolsChanged);
        Assert.True(await sent.WaitAsync(DistributionInstance.Detector));
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] a transient distributor is built once: the instance built at start "
                        + "is the one every publish uses")]
    public async Task One_instance_serves_the_start_and_every_publish()
    {
        using var sent = new SemaphoreSlim(0);
        var built = new List<int>();
        var used = new List<int>();
        using var provider = Transient(() =>
        {
            var number = built.Count + 1;
            built.Add(number);
            return new DelegateDistributor((_, _) =>
            {
                used.Add(number);
                sent.Release();
            });
        });

        await StartedServices.CycleAsync(provider);
        for (var i = 0; i < Publishes; i++) await PublishAsync(provider, sent);

        Assert.Equal([1], built);
        Assert.Equal(Enumerable.Repeat(1, Publishes), used);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] a distributor whose construction failed is built again at the next "
                        + "use: the failure is not kept")]
    public async Task A_construction_failure_is_not_kept()
    {
        using var sent = new SemaphoreSlim(0);
        var attempts = 0;
        using var provider = Transient(() => Interlocked.Increment(ref attempts) == 1
            ? throw new InvalidOperationException("bus not connected")
            : new DelegateDistributor((_, _) => sent.Release()));
        var signal = (InMemoryMcpChangeSignal)provider.GetRequiredService<IMcpChangeSignal>();

        signal.Publish(McpSignalKind.ToolsChanged);
        Assert.True(SpinWait.SpinUntil(() => signal.FailedCount == 1, DistributionInstance.Detector));
        await PublishAsync(provider, sent);

        Assert.Equal(2, attempts);
    }
}
