using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EventsListRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventsListChangedStreamTests
{
    private static TaskCompletionSource Source() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static Func<CancellationToken, Task> Blocked(TaskCompletionSource entered, Task release) =>
        async token =>
        {
            entered.TrySetResult();
            await release.WaitAsync(token);
        };

    private const string OtherPayload = """{"type":"object","properties":{"count":{"type":"integer"}}}""";

    [Theory(DisplayName = "[SEC][UC-045] [APIL-167 AC1] an added, removed or replaced event type and a host signal "
                          + "each write one events list_changed with the subscriptionId and no type name")]
    [InlineData("add")]
    [InlineData("remove")]
    [InlineData("replace")]
    [InlineData("publish")]
    public async Task A_change_notifies_once(string change)
    {
        using var rig = new EventsListRig();
        rig.Add("seed");
        var call = await rig.OpenAsync(Events, EventsHonoured, "\"sub-7\"");

        if (change == "add") rig.Add("secret_type");
        if (change == "remove") rig.Types.Remove("seed");
        if (change == "replace")
            rig.Types.Apply(
            [
                McpEventTypeChange.Remove("seed"),
                McpEventTypeChange.Add(EventsCoreFixtures.Type("seed") with { PayloadSchema = OtherPayload })
            ]);
        if (change == "publish") rig.Signal.Publish(McpSignalKind.EventsChanged);

        Assert.Equal(Notification("\"sub-7\""), await call.Sink.NextAsync());
        await ListChangedRig.NothingElseAsync(call);
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-167 AC1] a signal received from a distributor notifies an opted-in "
                        + "stream")]
    public async Task A_received_signal_notifies()
    {
        using var rig = new EventsListRig(builtIn: true);
        var call = await rig.OpenAsync(Events, EventsHonoured);

        rig.Services.GetRequiredService<McpSignalReceiver>().Receive(McpSignalKind.EventsChanged, Guid.NewGuid());

        Assert.Equal(Notification("1"), await call.Sink.NextAsync());
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-167 AC2] each stream is told of the kinds it asked for and of no other")]
    public async Task Each_kind_reaches_who_asked_for_it()
    {
        using var rig = new EventsListRig();
        var tools = await rig.OpenAsync(McpListenRig.ToolsFilter, ListChangedRig.Honoured, "1");
        var events = await rig.OpenAsync(Events, EventsHonoured, "2");
        var both = await rig.OpenAsync(Both, BothHonoured, "3");

        rig.Signal.Publish(McpSignalKind.EventsChanged);

        Assert.Equal(Notification("2"), await events.Sink.NextAsync());
        Assert.Equal(Notification("3"), await both.Sink.NextAsync());
        await ListChangedRig.NothingElseAsync(tools);

        rig.Signal.Publish(McpSignalKind.ToolsChanged);

        Assert.Equal(ListChangedRig.Notification("1"), await tools.Sink.NextAsync());
        Assert.Equal(ListChangedRig.Notification("3"), await both.Sink.NextAsync());
        await ListChangedRig.NothingElseAsync(events);
        await tools.CloseAsync();
        await events.CloseAsync();
        await both.CloseAsync();
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-167 AC2] a signal of a kind that is not defined notifies no stream")]
    [InlineData(0)]
    [InlineData(3)]
    public async Task An_unknown_kind_reaches_nobody(int kind)
    {
        using var rig = new EventsListRig();
        var call = await rig.OpenAsync(Both, BothHonoured);
        var counted = rig.Registry.Changes;

        rig.Signal.Publish((McpSignalKind)kind);

        Assert.Equal(counted, rig.Registry.Changes);
        await ListChangedRig.NothingElseAsync(call);
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[UC-045] [APIL-167 AC5] one batch of changes is one notification")]
    public async Task A_batch_is_one_notification()
    {
        using var rig = new EventsListRig();
        var call = await rig.OpenAsync(Events, EventsHonoured);

        rig.Types.Apply(
        [
            McpEventTypeChange.Add(EventsCoreFixtures.Type("a")),
            McpEventTypeChange.Add(EventsCoreFixtures.Type("b")),
        ]);

        Assert.Equal(Notification("1"), await call.Sink.NextAsync());
        await ListChangedRig.NothingElseAsync(call);
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-167 AC8] with a queue of one, both kinds wait behind a stalled write, "
                        + "the stream is kept and both arrive; repeats merge")]
    public async Task Two_kinds_do_not_fill_the_queue()
    {
        using var rig = new EventsListRig(options => options.StreamQueueFrames = 1);
        var call = await rig.OpenAsync(Both, BothHonoured);
        var entered = Source();
        var release = Source();
        call.Sink.Gate = Blocked(entered, release.Task);
        rig.Signal.Publish(McpSignalKind.ToolsChanged);
        await entered.Task.WaitAsync(McpListenRig.Detector);

        for (var change = 0; change < 3; change++)
        {
            rig.Signal.Publish(McpSignalKind.EventsChanged);
            rig.Signal.Publish(McpSignalKind.ToolsChanged);
        }

        Assert.False(call.Subscription.Dropped.IsCancellationRequested);
        release.SetResult();
        Assert.Equal(ListChangedRig.Notification("1"), await call.Sink.NextAsync());
        Assert.Equal(Notification("1"), await call.Sink.NextAsync());
        Assert.Equal(ListChangedRig.Notification("1"), await call.Sink.NextAsync());
        await ListChangedRig.NothingElseAsync(call);
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-167 AC3] a change of either kind signalled while the acknowledgement is "
                        + "written follows it")]
    public async Task A_change_during_the_acknowledgement_is_delivered()
    {
        using var rig = new EventsListRig();
        var added = rig.Registry.NextAdded;
        var entered = Source();
        var release = Source();
        var call = await rig.StartAsync(Both, gate: Blocked(entered, release.Task));
        await entered.Task.WaitAsync(McpListenRig.Detector);

        rig.Signal.Publish(McpSignalKind.ToolsChanged);
        rig.Signal.Publish(McpSignalKind.EventsChanged);
        release.SetResult();

        Assert.Equal(McpListenRig.Acknowledged("1", BothHonoured), await call.Sink.NextAsync());
        call.Subscription = await added.WaitAsync(McpListenRig.Detector);
        Assert.Equal(ListChangedRig.Notification("1"), await call.Sink.NextAsync());
        Assert.Equal(Notification("1"), await call.Sink.NextAsync());
        await ListChangedRig.NothingElseAsync(call);
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-167 AC4] a stalled writer does not delay another stream and a failing "
                        + "writer removes only its own")]
    public async Task Streams_are_isolated()
    {
        using var rig = new EventsListRig();
        var stalled = await rig.OpenAsync(Events, EventsHonoured, "1");
        var failing = await rig.OpenAsync(Events, EventsHonoured, "2");
        var healthy = await rig.OpenAsync(Events, EventsHonoured, "3");
        var entered = Source();
        var release = Source();
        stalled.Sink.Gate = Blocked(entered, release.Task);
        failing.Sink.Gate = _ => Task.FromException(new IOException("gone"));

        rig.Signal.Publish(McpSignalKind.EventsChanged);

        Assert.Equal(Notification("3"), await healthy.Sink.NextAsync());
        await entered.Task.WaitAsync(McpListenRig.Detector);
        await rig.Registry.Removal(failing.Subscription).WaitAsync(McpListenRig.Detector);
        Assert.Equal(2, rig.Registry.Open.Count);
        release.SetResult();
        Assert.Equal(Notification("1"), await stalled.Sink.NextAsync());

        failing.Subscription.NotifyEventsChanged();

        Assert.False(failing.Subscription.Dropped.IsCancellationRequested);
        await failing.EndedAsync();
        await stalled.CloseAsync();
        await healthy.CloseAsync();
    }
}
