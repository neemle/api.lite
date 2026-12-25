using Microsoft.Extensions.DependencyInjection;
using Xunit;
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
        var source = new PushSource
        {
            Answer = (number, _, _) => number switch
            {
                1 => ValueTask.FromResult(PushSource.Batch("c1")),
                4 => ValueTask.FromResult(PushSource.Batch("c4", PushSource.Occurrence("evt_1", "c4"))),
                _ => throw new OperationCanceledException("secret"),
            },
        };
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
        var source = new PushSource
        {
            Answer = (number, _, _) => number == 1
                ? ValueTask.FromResult(PushSource.Batch("c1"))
                : throw new InvalidOperationException("secret"),
        };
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
        var source = new PushSource
        {
            Answer = (number, _, _) => number == 1
                ? ValueTask.FromResult(PushSource.Batch("c1"))
                : throw new InvalidOperationException("secret"),
        };
        using var rig = Sourced(source);
        var writes = 0;
        var call = await rig.ActiveAsync(new PushAsk(Params())
        {
            Gate = _ => ++writes == 1 ? Task.CompletedTask : throw new IOException("gone"),
        });

        await rig.TickAsync();
        await call.EndedAsync();

        Assert.Equal((0, 0, 0), (call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] a refusal in flight terminates with its message")]
    public async Task A_refusal_in_flight()
    {
        var source = new PushSource
        {
            Answer = (number, _, _) => number == 1
                ? ValueTask.FromResult(PushSource.Batch("c1"))
                : throw McpEventRefusedException.Invalid("cursor"),
        };
        using var rig = Sourced(source);
        var call = await rig.ActiveAsync();

        await rig.TickAsync();

        Assert.Equal(Terminated(-32602, "Invalid params: cursor"), await call.NextAsync());
        Assert.Equal(Completed(), await call.NextAsync());
        await call.EndedAsync();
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

    private static PushRig Sourced(PushSource source, Action<McpOptions>? configure = null) =>
        new(configure, services => services.AddSingleton<IMcpEventSource>(source));
}
