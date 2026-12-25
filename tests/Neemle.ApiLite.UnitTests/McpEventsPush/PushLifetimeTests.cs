using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PushRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushLifetimeTests
{
    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC5] every aborted stream frees its registration and its slot, and "
                        + "nothing is written after the abort")]
    public async Task Open_and_abort()
    {
        using var rig = new PushRig(options => options.MaxStreams = 1);

        for (var i = 0; i < 50; i++)
        {
            var call = await rig.ActiveAsync();
            await call.CloseAsync();
            Assert.Equal((0, 0, 0), (call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken));
        }
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC5] application stopping sends the final result and ends the "
                        + "stream")]
    public async Task Stopping()
    {
        using var rig = new PushRig();
        var call = await rig.ActiveAsync(new PushAsk(Params()) { Id = "\"s-1\"" });
        await rig.Clock.ArmedAsync();

        await rig.Stopping.CancelAsync();

        Assert.Equal(Completed("\"s-1\""), await call.NextAsync());
        await call.EndedAsync();
        Assert.Equal((0, 0), (rig.Streams.Count, rig.Budget.Taken));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC5] stopping or abort ends a read that does not return; only "
                          + "stopping is answered with the final result")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_read_that_hangs(bool stopping)
    {
        var hanging = new TaskCompletionSource();
        var source = new PushSource
        {
            Answer = async (number, _, token) =>
            {
                if (number == 1) return PushSource.Batch("c");
                hanging.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return PushSource.Batch("c");
            },
        };
        using var rig = new PushRig(services: services => services.AddSingleton<IMcpEventSource>(source));
        var call = await rig.ActiveAsync();
        await rig.TickAsync();
        await hanging.Task.WaitAsync(McpListenRig.Detector);

        if (stopping) await rig.Stopping.CancelAsync();
        else call.Lifetime.Disconnect();
        await call.EndedAsync();

        Assert.Equal(stopping ? 1 : 0, call.Sink.Unread);
        if (stopping) Assert.Equal(Completed(), await call.NextAsync());
        Assert.Equal((0, 0), (rig.Streams.Count, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC5] a client that leaves during the first read keeps no slot")]
    public async Task Gone_during_the_first_read()
    {
        var source = new PushSource
        {
            Answer = async (_, _, token) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return PushSource.Batch("c");
            },
        };
        using var rig = new PushRig(services: services => services.AddSingleton<IMcpEventSource>(source));
        var call = await rig.StartAsync(new PushAsk(Params()));

        call.Lifetime.Disconnect();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(call.EndedAsync);
        Assert.Equal((0, 0, 0), (call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken));
    }
}
