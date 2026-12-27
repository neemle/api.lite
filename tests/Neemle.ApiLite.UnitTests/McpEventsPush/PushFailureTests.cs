using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;
using static Neemle.ApiLite.Tests.PushRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushFailureTests
{
    private static readonly string Failed =
        Notification("error", "\"error\":{\"code\":-32603,\"message\":\"Internal error\"}");

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] a failing source gives one error per failure run without its "
                        + "text, heartbeats go on and delivery resumes from the same cursor")]
    public async Task A_failure_run()
    {
        var reads = 0;
        var source = new PollSource(_ => ++reads switch
        {
            1 => Batch("c1"),
            4 => Batch("c4", Occurrence("evt_1", "c4")),
            _ => throw new OperationCanceledException("secret"),
        });
        using var rig = Sourced(source);
        var call = await rig.ActiveAsync();

        await rig.TickAsync();
        Assert.Equal(Failed, await call.NextAsync());
        await rig.TickAsync();
        await rig.Clock.ArmedAsync();
        var silent = call.Sink.Unread;
        rig.Clock.Advance(1000);
        Assert.Equal("evt_1", await call.EventIdAsync());
        await rig.TickAsync();
        Assert.Equal(Failed, await call.NextAsync());

        Assert.Equal(0, silent);
        Assert.Equal([null, "c1", "c1", "c1", "c4"], source.Reads.Select(x => x.Cursor));
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] heartbeats continue while the source fails")]
    public async Task Heartbeats_continue()
    {
        var source = FailingAfterFirst(false);
        using var rig = Sourced(source, options => options.EventHeartbeatMs = 1500);
        var call = await rig.ActiveAsync();

        await rig.TickAsync();
        Assert.Equal(Failed, await call.NextAsync());
        await rig.TickAsync();
        await rig.TickAsync(500);

        Assert.Equal(Notification("heartbeat", "\"cursor\":\"c1\""), await call.NextAsync());
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] an error frame that cannot be written ends the stream")]
    public async Task The_error_is_not_written()
    {
        var source = FailingAfterFirst(false);
        using var rig = Sourced(source);
        var call = await rig.ActiveAsync(new PushAsk(Params()) { Gate = FailsWhen(write => write > 1) });

        await rig.TickAsync();
        await call.EndedAsync();

        Assert.Equal((0, 0, 0), (call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] a refusal in flight terminates with its message")]
    public async Task A_refusal_in_flight()
    {
        var source = FailingAfterFirst(true);
        using var rig = Sourced(source);
        var call = await rig.ActiveAsync();

        await rig.TickAsync();

        await call.TerminatedAsync(Terminated(-32602, "Invalid params: cursor"));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] a gap sends active truncated before the remaining events and "
                        + "the stream goes on")]
    public async Task A_gap()
    {
        using var rig = new PushRig(options => options.EventRingCapacity = 2);
        var head = await rig.HeadAsync();
        var call = await rig.ActiveAsync();

        for (var i = 1; i <= 4; i++) await rig.PublishAsync("evt_" + i);
        await rig.TickAsync();

        Assert.Equal(Active(head, truncated: true), await call.NextAsync());
        Assert.Equal("evt_3", await call.EventIdAsync());
        Assert.Equal("evt_4", await call.EventIdAsync());
        await rig.PublishAsync("evt_5");
        await rig.TickAsync();
        Assert.Equal("evt_5", await call.EventIdAsync());
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] maxAgeMs limits the replay and never a later live delivery")]
    public async Task The_age_limits_the_replay_only()
    {
        using var rig = new PushRig(options => options.EventMaxEventsBound = 1);
        var from = await rig.HeadAsync();
        await rig.PublishAsync("evt_old");
        rig.Clock.Advance(5000);
        await rig.PublishAsync("evt_1");
        await rig.PublishAsync("evt_2");

        var call = await rig.OpenAsync(new PushAsk(Params(from, "\"maxAgeMs\":500")));
        var active = await call.ParamsAsync("active");
        var replayed = (await call.EventIdAsync(), await call.EventIdAsync());
        await rig.PublishAsync("evt_live");
        await rig.TickAsync();

        Assert.True(active.GetProperty("truncated").GetBoolean());
        Assert.Equal(("evt_1", "evt_2"), replayed);
        Assert.Equal("evt_live", await call.EventIdAsync());
        await call.CloseAsync();
    }

    public static TheoryData<string> Unusable => ["no batch", "no events", "no cursor"];

    public static TheoryData<string> Unrenderable =>
        ["no occurrence", "no data", "disposed data", "no occurrence cursor"];

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC6] a first batch that cannot be used is -32603 and keeps no "
                          + "slot")]
    [MemberData(nameof(Unusable))]
    public async Task The_first_batch_cannot_be_used(string shape)
    {
        using var rig = Sourced(new PollSource(_ => BrokenBatches.Of(shape)));

        var call = await rig.StartAsync(new PushAsk(Params()));

        Assert.Equal(Failure(-32603, "Internal error"), await call.RefusedAsync());
        Assert.Equal((200, 0, 0), (call.Context.Response.StatusCode, rig.Streams.Count, rig.Budget.Taken));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC11] a later batch that cannot be used gives one error and "
                          + "delivery resumes from the same cursor")]
    [MemberData(nameof(Unusable))]
    public async Task A_later_batch_cannot_be_used(string shape)
    {
        var reads = 0;
        var source = new PollSource(_ => ++reads switch
        {
            1 => Batch("c1"),
            2 or 3 => BrokenBatches.Of(shape),
            _ => Batch("c4", Occurrence("evt_1", "c4")),
        });
        using var rig = Sourced(source);
        var call = await rig.ActiveAsync();

        await rig.TickAsync();
        Assert.Equal(Failed, await call.NextAsync());
        await rig.TickAsync();
        await rig.TickAsync();

        Assert.Equal("evt_1", await call.EventIdAsync());
        Assert.Equal([null, "c1", "c1", "c1"], source.Reads.Select(x => x.Cursor));
        await call.CloseAsync();
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC11] an occurrence that cannot be rendered gives the error frame "
                          + "and is passed; the ones around it are delivered")]
    [MemberData(nameof(Unrenderable))]
    public async Task An_occurrence_cannot_be_rendered(string shape)
    {
        var reads = 0;
        var source = new PollSource(_ => ++reads switch
        {
            1 => Batch("c1"),
            2 => Batch(
                "c9", Occurrence("evt_g", "g"), BrokenBatches.Occurrence(shape, "b"), Occurrence("evt_h", "h")),
            _ => Batch("c10", Occurrence("evt_1", "c10")),
        });
        using var rig = Sourced(source);
        var call = await rig.ActiveAsync();

        await rig.TickAsync();
        Assert.Equal("evt_g", await call.EventIdAsync());
        Assert.Equal(Failed, await call.NextAsync());
        Assert.Equal("evt_h", await call.EventIdAsync());
        await rig.TickAsync();

        Assert.Equal("evt_1", await call.EventIdAsync());
        Assert.Equal([null, "c1", "c9"], source.Reads.Select(x => x.Cursor));
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] an occurrence of the first batch that cannot be rendered gives "
                        + "the error frame after active and the stream stays open")]
    public async Task An_occurrence_of_the_first_batch()
    {
        using var rig = Sourced(new PollSource(_ => BrokenBatches.Of("no data")));
        var call = await rig.ActiveAsync();

        Assert.Equal(Failed, await call.NextAsync());

        Assert.Equal((false, 1), (call.Run.IsCompleted, rig.Streams.Count));
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] batches of nothing but occurrences that cannot be rendered are "
                        + "one failure run")]
    public async Task A_run_across_batches()
    {
        var reads = 0;
        var source = new PollSource(_ => ++reads switch
        {
            1 => Batch("c1"),
            2 => Batch("c2", BrokenBatches.Occurrence("no data", "a")),
            3 => Batch("c3", BrokenBatches.Occurrence("no data", "b")),
            _ => Batch("c4", Occurrence("evt_1", "c4")),
        });
        using var rig = Sourced(source);
        var call = await rig.ActiveAsync();

        await rig.TickAsync();
        Assert.Equal(Failed, await call.NextAsync());
        await rig.TickAsync();
        await rig.TickAsync();

        Assert.Equal("evt_1", await call.EventIdAsync());
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] a delivered occurrence ends the failure run, so the next one "
                        + "gives an error frame again")]
    public async Task A_run_ends_at_a_delivery()
    {
        var reads = 0;
        var source = new PollSource(_ => ++reads switch
        {
            1 => Batch("c1"),
            2 => Batch(
                "c2", BrokenBatches.Occurrence("no data", "a"), Occurrence("evt_g", "g"),
                BrokenBatches.Occurrence("no data", "b")),
            _ => Batch("c3", Occurrence("evt_1", "c3")),
        });
        using var rig = Sourced(source);
        var call = await rig.ActiveAsync();

        await rig.TickAsync();

        Assert.Equal(Failed, await call.NextAsync());
        Assert.Equal("evt_g", await call.EventIdAsync());
        Assert.Equal(Failed, await call.NextAsync());
        await call.CloseAsync();
    }

    private static PollSource FailingAfterFirst(bool refusing)
    {
        var reads = 0;
        return new PollSource(_ => ++reads == 1
            ? Batch("c1")
            : throw (refusing
                ? McpEventRefusedException.Invalid("cursor")
                : new InvalidOperationException("secret")));
    }

    private static PushRig Sourced(PollSource source, Action<McpOptions>? configure = null) =>
        new(configure, services => services.AddSingleton<IMcpEventSource>(source));
}
