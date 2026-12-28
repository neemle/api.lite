using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushStoppingTests
{
    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC5] application stopping ends a stream whose access check is "
                          + "pending, whether or not the check heeds its token")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_pending_check(bool heeds)
    {
        var blocked = false;
        var entered = new TaskCompletionSource();
        var never = new TaskCompletionSource<bool>();
        var security = new McpToolSecurity(McpToolAccess.Public, async call =>
        {
            if (!blocked) return true;
            entered.TrySetResult();
            return await (heeds ? never.Task.WaitAsync(call.CancellationToken) : never.Task);
        });
        using var rig = new PushRig(security: security);
        var call = await rig.ActiveAsync();

        blocked = true;
        await rig.PublishAsync("evt_1");
        await rig.TickAsync();
        await entered.Task.WaitAsync(McpListenRig.Detector);
        await rig.Stopping.CancelAsync();

        await call.CompletedAsync();
        await call.EndedAsync();
        Assert.Equal((0, 0, 0), (call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC5] application stopping inside a batch writes no further "
                        + "occurrence, only the final result")]
    public async Task Inside_a_batch()
    {
        using var rig = new PushRig();
        var from = await rig.HeadAsync();
        for (var i = 1; i <= 3; i++) await rig.PublishAsync("evt_" + i);
        var writes = 0;

        var call = await rig.ActiveAsync(new PushAsk(Params(from))
        {
            Gate = _ =>
            {
                if (++writes == 2) rig.Stopping.Cancel();
                return Task.CompletedTask;
            },
        });

        Assert.Equal("evt_1", await call.EventIdAsync());
        await call.CompletedAsync();
        await call.EndedAsync();
        Assert.Equal((0, 0, 0), (call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC5] application stopping during the first read is answered with the "
                        + "final result and keeps no slot")]
    public async Task During_the_first_read()
    {
        var source = new PushHangingSource(0) { OwnFailure = true };
        using var rig = new PushRig(services: services => services.AddSingleton<IMcpEventSource>(source));
        var call = await rig.StartAsync(new PushAsk(Params()));
        await source.Hanging.Task.WaitAsync(McpListenRig.Detector);

        await rig.Stopping.CancelAsync();

        Assert.Equal(Completed("1"), await call.RefusedAsync());
        Assert.Equal((200, 0, 0), (call.Context.Response.StatusCode, rig.Streams.Count, rig.Budget.Taken));
    }
}
