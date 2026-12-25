using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ReceivedKindTests
{
    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] a received kind the library does not define reaches no subscriber")]
    public async Task Undefined_kinds_are_ignored()
    {
        using var a = new DistributionInstance();

        foreach (var kind in new[] { 0, -1, 3, int.MaxValue })
            a.Receiver.Receive((McpSignalKind)kind, Guid.NewGuid());
        a.Signal.Publish(DistributionInstance.Marker);

        Assert.Empty(await a.HeardUntilMarkerAsync());
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] undefined received kinds take no room in a busy subscriber's queue: "
                        + "a local change behind them is not dropped")]
    public void Undefined_kinds_crowd_nothing_out()
    {
        using var a = new DistributionInstance();
        using var gate = new ManualResetEventSlim();
        using var entered = new ManualResetEventSlim();
        using var busy = a.Signal.Subscribe(_ =>
        {
            entered.Set();
            gate.Wait(DistributionInstance.Detector);
        });
        a.Signal.Publish(DistributionInstance.Marker);
        Assert.True(entered.Wait(DistributionInstance.Detector));

        for (var i = 0; i < InMemoryMcpChangeSignal.DefaultPendingLimit; i++)
            a.Receiver.Receive((McpSignalKind)3, Guid.NewGuid());
        a.Tools.Add(Tool("runtime.a"));
        var dropped = a.Signal.DroppedCount;
        gate.Set();

        Assert.Equal(0, dropped);
    }
}
