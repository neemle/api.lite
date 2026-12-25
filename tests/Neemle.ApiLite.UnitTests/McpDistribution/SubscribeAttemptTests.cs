using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class SubscribeAttemptTests
{
    private const int MostRefusals = 128;

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    // A discover that waits for the subscription holds a timer of its own on the rig's clock: with two of them the second
    // one has joined the wait of the first, and it is not answered.
    private static async Task JoinedAsync(SubscribeRig rig, Task second)
    {
        using var detector = new CancellationTokenSource(DistributionInstance.Detector);
        while (rig.Time.Armed < 2)
        {
            Assert.False(second.IsCompleted);
            await Task.Delay(1, detector.Token);
        }

        Assert.False(second.IsCompleted);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] a discover that arrives while a subscription is in progress waits "
                        + "with it, one that never returns holds no discover, and a late one is offered")]
    public async Task A_subscribe_in_progress_queues_nobody()
    {
        var signal = new HeldSignal();
        using var rig = new SubscribeRig(signal);
        try
        {
            var first = rig.DiscoverApart();
            Assert.True(signal.Entered.Wait(DistributionInstance.Detector));
            var second = rig.DiscoverApart();
            await JoinedAsync(rig, second);

            foreach (var waiting in new[] { first, second })
                Assert.Contains(
                    SubscribeRig.NotDeclared, await rig.AdvanceUntilAnsweredAsync(waiting), StringComparison.Ordinal);
            Assert.Contains(
                SubscribeRig.NotDeclared, await rig.DiscoverApart().WaitAsync(DistributionInstance.Detector),
                StringComparison.Ordinal);
            Assert.Equal(1, signal.Asked);
        }
        finally
        {
            signal.Release.Set();
        }

        await rig.DiscoverUntilAsync(SubscribeRig.Declared);
        Assert.Equal(1, signal.Asked);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] discovers that arrive during a subscription are offered it when it "
                        + "is accepted within the second")]
    public async Task Requests_during_an_attempt_are_offered_it()
    {
        var signal = new HeldSignal();
        using var rig = new SubscribeRig(signal);
        var first = rig.DiscoverApart();
        Assert.True(signal.Entered.Wait(DistributionInstance.Detector));
        var second = rig.DiscoverApart();
        await JoinedAsync(rig, second);

        signal.Release.Set();

        foreach (var answer in new[] { first, second })
            Assert.Contains(
                SubscribeRig.Declared, await answer.WaitAsync(DistributionInstance.Detector), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] a not offered answer given while the subscription is still in "
                        + "progress is not cacheable, and the offered one is")]
    public async Task A_pending_answer_is_not_cached()
    {
        var signal = new HeldSignal();
        using var rig = new SubscribeRig(signal);
        try
        {
            var pending = await rig.AdvanceUntilAnsweredAsync(rig.DiscoverApart());

            Assert.Contains(SubscribeRig.NotDeclared, pending, StringComparison.Ordinal);
            Assert.Contains("\"ttlMs\":0,", pending, StringComparison.Ordinal);
        }
        finally
        {
            signal.Release.Set();
        }

        var offered = await rig.DiscoverUntilAsync(SubscribeRig.Declared);
        Assert.Contains("\"ttlMs\":60000,", offered, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-044] [APIL-100] a subscription still in progress after the wait reads as not subscribed")]
    public async Task A_pending_subscription_is_not_subscribed()
    {
        var signal = new HeldSignal();
        using var rig = new SubscribeRig(signal);
        try
        {
            var outcome = await rig.AdvanceUntilAnsweredAsync(rig.Registry.AskAsync());

            Assert.False(outcome.IsCompleted);
        }
        finally
        {
            signal.Release.Set();
        }
    }

    [Fact(DisplayName = "[UC-044] [APIL-100] a subscription accepted after the services were disposed is ended")]
    public async Task A_late_subscription_is_ended()
    {
        var signal = new HeldSignal();
        using var rig = new SubscribeRig(signal);
        try
        {
            var first = rig.DiscoverApart();
            Assert.True(signal.Entered.Wait(DistributionInstance.Detector));
            await rig.AdvanceUntilAnsweredAsync(first);
            rig.Dispose();
            Assert.False(signal.Ended.IsSet);
        }
        finally
        {
            signal.Release.Set();
        }

        Assert.True(signal.Ended.Wait(DistributionInstance.Detector));
    }

    [Fact(DisplayName = "[UC-044] [APIL-100] a disposed listen registry asks for the subscription no more")]
    public async Task A_disposed_registry_asks_no_more()
    {
        var signal = new RegisteringThenThrowingSignal();
        var registry = new McpListenRegistry();
        registry.Attach(signal, new McpSignalStatus(), TimeProvider.System);
        Assert.False(await await registry.AskAsync());

        registry.Dispose();

        Assert.False(await await registry.AskAsync());
        Assert.Single(signal.Handlers);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] a signal that registers the handler and then throws is not asked "
                        + "again by every request: 100 discovers leave 2 handlers")]
    public async Task Requests_do_not_drive_the_attempts()
    {
        var signal = new RegisteringThenThrowingSignal();
        using var rig = new SubscribeRig(signal);

        for (var i = 0; i < 100; i++) await rig.DiscoverAsync();

        Assert.Equal(2, signal.Handlers.Count);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] after two refusals the pause doubles from one second, and the "
                        + "subscription is offered once the signal accepts")]
    public async Task The_pause_doubles()
    {
        var signal = new RegisteringThenThrowingSignal();
        using var rig = new SubscribeRig(signal);
        await rig.DiscoverAsync();
        await rig.DiscoverAsync();

        async Task<int> After(TimeSpan span)
        {
            rig.Time.Advance(span);
            await rig.DiscoverAsync();
            return signal.Handlers.Count;
        }

        Assert.Equal(2, await After(Second - Tick));
        Assert.Equal(3, await After(Tick));
        Assert.Equal(3, await After((2 * Second) - Tick));
        Assert.Equal(4, await After(Tick));
        signal.Refusing = false;
        rig.Time.Advance(4 * Second);
        Assert.Contains(SubscribeRig.Declared, await rig.DiscoverAsync(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] the pause stops growing at five minutes and the attempts stop at "
                        + "128, so the handlers a throwing signal keeps are bounded")]
    public async Task The_attempts_are_bounded()
    {
        var signal = new RegisteringThenThrowingSignal();
        using var rig = new SubscribeRig(signal);

        for (var i = 0; i < 2 * MostRefusals; i++)
        {
            await rig.DiscoverAsync();
            rig.Time.Advance(TimeSpan.FromMinutes(5));
        }

        Assert.Equal(MostRefusals, signal.Handlers.Count);
        signal.Refusing = false;
        Assert.Contains(SubscribeRig.NotDeclared, await rig.DiscoverAsync(), StringComparison.Ordinal);
    }
}
