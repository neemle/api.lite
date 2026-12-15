using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class SignalForwardingTests
{
    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC1] a registry mutation on A notifies B's subscribers exactly once "
                        + "through a function-call distributor, and A's own exactly once")]
    public async Task A_mutation_reaches_the_other_instance_once()
    {
        var bus = new PeerDistributor();
        using var a = DistributionInstance.With(bus);
        using var b = DistributionInstance.With(new PeerDistributor());
        bus.Peers = [() => b.Receiver];

        a.Tools.Add(Tool("runtime.a"));
        a.Signal.Publish(DistributionInstance.Marker);
        await bus.SentUntilMarkerAsync();
        b.Signal.Publish(DistributionInstance.Marker);

        Assert.Equal([McpSignalKind.ToolsChanged], await b.HeardUntilMarkerAsync());
        Assert.Equal([McpSignalKind.ToolsChanged], await a.HeardUntilMarkerAsync());
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC2] a signal received from a remote is delivered locally and is not "
                        + "published to the distributor again")]
    public async Task A_received_signal_is_not_echoed()
    {
        var toB = new PeerDistributor();
        var toA = new PeerDistributor();
        using var a = DistributionInstance.With(toB);
        using var b = DistributionInstance.With(toA);
        toB.Peers = [() => b.Receiver];
        toA.Peers = [() => a.Receiver];

        a.Tools.Add(Tool("runtime.a"));
        a.Signal.Publish(DistributionInstance.Marker);
        await toB.SentUntilMarkerAsync();
        b.Signal.Publish(DistributionInstance.Marker);
        Assert.Equal([McpSignalKind.ToolsChanged], await b.HeardUntilMarkerAsync());

        Assert.Empty(await toA.SentUntilMarkerAsync());
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC2] a bus that hands an instance its own signal back adds no second "
                        + "delivery there")]
    public async Task The_own_origin_is_dropped()
    {
        var bus = new PeerDistributor();
        using var a = DistributionInstance.With(bus);
        using var b = DistributionInstance.With(new PeerDistributor());
        bus.Peers = [() => a.Receiver, () => b.Receiver];

        a.Tools.Add(Tool("runtime.a"));
        Assert.Equal(McpSignalKind.ToolsChanged, await bus.NextSentAsync());
        a.Signal.Publish(DistributionInstance.Marker);

        Assert.Equal([McpSignalKind.ToolsChanged], await a.HeardUntilMarkerAsync());
        Assert.Equal(McpSignalKind.ToolsChanged, await b.NextAsync());
    }

    [Fact(DisplayName = "[UC-044] [APIL-100] the distributor is handed the origin id of the instance that published")]
    public async Task The_origin_travels_with_the_signal()
    {
        var told = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var a = DistributionInstance.With(new DelegateDistributor((_, origin) => told.TrySetResult(origin)));

        a.Signal.Publish(McpSignalKind.ToolsChanged);

        Assert.Equal(a.Signal.InstanceId, await told.Task.WaitAsync(DistributionInstance.Detector));
    }
}
