using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class PendingListenTests
{
    private static async Task<McpListenCall> OpenPendingAsync(SubscribeRig rig, HeldSignal signal)
    {
        var opening = rig.ListenApart();
        Assert.True(signal.Entered.Wait(DistributionInstance.Detector));
        var call = await rig.AdvanceUntilAnsweredAsync(opening);
        Assert.Equal(0, call.Sink.Unread);
        return call;
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] a listen opened while a slow subscription is still in progress is "
                        + "acknowledged once it is accepted, and is told of later changes")]
    public async Task A_slow_acceptance_is_acknowledged_and_told()
    {
        var signal = new HeldSignal();
        using var rig = new SubscribeRig(signal);
        var added = rig.Registry.NextAdded;
        var call = await OpenPendingAsync(rig, signal);

        signal.Release.Set();

        Assert.Equal(McpListenRig.Acknowledged("1", ListChangedRig.Honoured), await call.Sink.NextAsync());
        call.Subscription = await added.WaitAsync(McpListenRig.Detector);
        rig.Tools.Add(Tool("runtime.a"));
        Assert.Equal(ListChangedRig.Notification("1"), await call.Sink.NextAsync());
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] a listen whose pending subscription is then refused is acknowledged "
                        + "empty and stays silent when a later attempt succeeds")]
    public async Task A_late_refusal_is_acknowledged_empty()
    {
        var signal = new HeldSignal { Fails = true };
        using var rig = new SubscribeRig(signal);
        var added = rig.Registry.NextAdded;
        var call = await OpenPendingAsync(rig, signal);

        signal.Release.Set();

        Assert.Equal(McpListenRig.Acknowledged("1", "{}"), await call.Sink.NextAsync());
        call.Subscription = await added.WaitAsync(McpListenRig.Detector);
        signal.Fails = false;
        await rig.DiscoverUntilAsync(SubscribeRig.Declared);
        rig.Tools.Add(Tool("runtime.a"));
        await ListChangedRig.NothingElseAsync(call);
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] a client that leaves while the subscription is pending ends its "
                        + "request with nothing written")]
    public async Task A_client_may_leave_a_pending_listen()
    {
        var signal = new HeldSignal();
        using var rig = new SubscribeRig(signal);
        try
        {
            var call = await OpenPendingAsync(rig, signal);

            await call.CloseAsync();

            Assert.Equal(0, call.Sink.Unread);
            Assert.Empty(rig.Registry.Open);
        }
        finally
        {
            signal.Release.Set();
        }
    }
}
