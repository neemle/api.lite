using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ListChangedStreamTests
{
    private const int Racers = 8;

    private const int Rounds = 2000;

    private static TaskCompletionSource Source() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static Thread Racer(Barrier barrier, Func<McpListenSubscription?> next) => new(() =>
    {
        while (barrier.SignalAndWait(McpListenRig.Detector) && next() is { } subscription)
        {
            subscription.NotifyToolsChanged();
            if (!barrier.SignalAndWait(McpListenRig.Detector)) return;
        }
    }) { IsBackground = true };

    private static Func<CancellationToken, Task> Blocked(TaskCompletionSource entered, Task release) =>
        async token =>
        {
            entered.TrySetResult();
            await release.WaitAsync(token);
        };

    [Fact(DisplayName = "[SEC][UC-044] [APIL-98 AC6] a stalled writer on one stream does not hold back the delivery "
                        + "to another: the other is written first, the stalled one after it is released")]
    public async Task A_stalled_writer_is_isolated()
    {
        using var rig = new ListChangedRig();
        var stalled = await rig.OpenAsync(id: "1");
        var healthy = await rig.OpenAsync(id: "2");
        var entered = Source();
        var release = Source();
        stalled.Sink.Gate = Blocked(entered, release.Task);

        var published = Task.Run(rig.Changed);
        Assert.Equal(ListChangedRig.Notification("2"), await healthy.Sink.NextAsync());
        await published.WaitAsync(McpListenRig.Detector);
        await entered.Task.WaitAsync(McpListenRig.Detector);
        Assert.Equal(0, stalled.Sink.Unread);
        release.SetResult();

        Assert.Equal(ListChangedRig.Notification("1"), await stalled.Sink.NextAsync());
        await stalled.CloseAsync();
        await healthy.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-98 AC6] a failing writer removes only its own stream and the others "
                        + "go on being notified")]
    public async Task A_failing_writer_removes_only_its_stream()
    {
        using var rig = new ListChangedRig();
        var failing = await rig.OpenAsync(id: "1");
        var healthy = await rig.OpenAsync(id: "2");
        failing.Sink.Gate = _ => Task.FromException(new IOException("gone"));

        rig.Changed();
        await rig.Registry.Removal(failing.Subscription).WaitAsync(McpListenRig.Detector);

        Assert.Equal([healthy.Subscription], rig.Registry.Open);
        Assert.Equal(ListChangedRig.Notification("2"), await healthy.Sink.NextAsync());
        rig.Changed();
        Assert.Equal(ListChangedRig.Notification("2"), await healthy.Sink.NextAsync());
        await failing.EndedAsync();
        await healthy.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-98] repeated changes merge into the one waiting notification, so a slow "
                        + "reader is not dropped for them")]
    public async Task Waiting_notifications_are_merged()
    {
        using var rig = new ListChangedRig(options => options.StreamQueueFrames = 1);
        var call = await rig.OpenAsync();
        var entered = Source();
        var release = Source();
        call.Sink.Gate = Blocked(entered, release.Task);
        rig.Changed();
        await entered.Task.WaitAsync(McpListenRig.Detector);

        for (var change = 0; change < 5; change++) rig.Changed();

        Assert.False(call.Subscription.Dropped.IsCancellationRequested);
        release.SetResult();
        Assert.Equal(ListChangedRig.Notification("1"), await call.Sink.NextAsync());
        Assert.Equal(ListChangedRig.Notification("1"), await call.Sink.NextAsync());
        await ListChangedRig.NothingElseAsync(call);
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-98] a change signalled while the acknowledgement is being written "
                        + "follows the acknowledgement")]
    public async Task A_change_during_the_acknowledgement_is_delivered()
    {
        using var rig = new ListChangedRig();
        var added = rig.Registry.NextAdded;
        var entered = Source();
        var release = Source();
        var call = await rig.StartAsync(gate: Blocked(entered, release.Task));
        await entered.Task.WaitAsync(McpListenRig.Detector);

        rig.Changed();
        release.SetResult();

        Assert.Equal(McpListenRig.Acknowledged("1", ListChangedRig.Honoured), await call.Sink.NextAsync());
        call.Subscription = await added.WaitAsync(McpListenRig.Detector);
        Assert.Equal(ListChangedRig.Notification("1"), await call.Sink.NextAsync());
        await ListChangedRig.NothingElseAsync(call);
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-98] notifications racing from many threads queue one frame and "
                        + "never drop the stream")]
    public void Racing_notifications_queue_one_frame()
    {
        using var barrier = new Barrier(Racers + 1);
        McpListenSubscription? raced = null;
        var racers = Enumerable.Range(0, Racers).Select(_ => Racer(barrier, () => raced)).ToList();
        racers.ForEach(racer => racer.Start());
        try
        {
            for (var round = 0; round < Rounds; round++)
            {
                raced = new McpListenSubscription("1", new McpCaller(null), true, 1);
                Assert.True(barrier.SignalAndWait(McpListenRig.Detector), "the racers did not start");
                Assert.True(barrier.SignalAndWait(McpListenRig.Detector), "the racers did not finish");
                Assert.False(raced.Dropped.IsCancellationRequested, $"dropped in round {round}");
            }
        }
        finally
        {
            raced = null;
            barrier.SignalAndWait(McpListenRig.Detector);
            racers.ForEach(racer => racer.Join(McpListenRig.Detector));
        }
    }
}
