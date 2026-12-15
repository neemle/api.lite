using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class BuiltInSubscriptionTests
{
    private const int Callers = 8;

    private static ServiceProvider Default() =>
        new ServiceCollection().AddLogging().AddApiLite().BuildServiceProvider();

    private static int Refused(McpListenRegistry registry)
    {
        using var barrier = new Barrier(Callers);
        var refused = 0;
        var threads = Enumerable.Range(0, Callers).Select(_ => new Thread(() =>
        {
            barrier.SignalAndWait(DistributionInstance.Detector);
            var asked = registry.AskAsync();
            if (asked is not { IsCompletedSuccessfully: true, Result: { IsCompletedSuccessfully: true, Result: true } })
                Interlocked.Increment(ref refused);
        })).ToList();
        threads.ForEach(x => x.Start());
        threads.ForEach(x => Assert.True(x.Join(DistributionInstance.Detector)));
        return refused;
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC3] the built-in signal is subscribed by the time the listen "
                        + "registry exists")]
    public void The_built_in_signal_is_subscribed_inline()
    {
        using var provider = Default();

        provider.GetRequiredService<McpListenRegistry>();

        var signal = (InMemoryMcpChangeSignal)provider.GetRequiredService<IMcpChangeSignal>();
        Assert.Equal(1, signal.SubscriberCount);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC3] concurrent first requests on a default host are all offered "
                        + "list_changed")]
    public void Concurrent_first_requests_are_all_offered()
    {
        var refused = 0;
        for (var round = 0; round < 50; round++)
        {
            using var provider = Default();
            refused += Refused(provider.GetRequiredService<McpListenRegistry>());
        }

        Assert.Equal(0, refused);
    }
}
