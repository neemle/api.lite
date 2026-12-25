using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;
using static Neemle.ApiLite.Tests.PushRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushSlotTests
{
    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC4] beyond MaxStreams, listen and events mixed, the stream is 503 "
                        + "-32025 and the open ones stay")]
    public async Task The_excess_stream()
    {
        using var rig = new PushRig(options => options.MaxStreams = 2);
        var listen = await rig.StartAsync(
            new PushAsk("""{"notifications":{}}""") { Method = "subscriptions/listen" });
        await listen.Sink.NextAsync();
        var events = await rig.ActiveAsync();

        var refused = await rig.StartAsync(new PushAsk(Params()));

        Assert.Equal(Exhausted(2), await refused.RefusedAsync());
        Assert.Equal(503, refused.Context.Response.StatusCode);
        Assert.Equal("5", refused.Context.Response.Headers.RetryAfter);
        Assert.Equal((false, false, 1, 2), (
            listen.Run.IsCompleted, events.Run.IsCompleted, rig.Streams.Count, rig.Budget.Taken));
        await events.CloseAsync();
        await listen.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC4] a write not finished within ProgressWriteTimeout aborts that "
                        + "stream and frees its slot; it reads nothing meanwhile and another gets every occurrence")]
    public async Task A_stalled_writer()
    {
        var entered = new TaskCompletionSource();
        var readers = new List<string?>();
        var source = Endless(readers);
        using var rig = new PushRig(services: services => services.AddSingleton<IMcpEventSource>(source));
        var slow = await rig.OpenAsync(new PushAsk(Params())
        {
            User = EventsCoreFixtures.Other,
            Gate = Stalling(entered),
        });
        await entered.Task.WaitAsync(McpListenRig.Detector);
        var quick = await rig.ActiveAsync();
        Assert.Equal("evt", await quick.EventIdAsync());

        for (var i = 0; i < 3; i++)
        {
            await rig.TickAsync();
            Assert.Equal("evt", await quick.EventIdAsync());
        }

        rig.Clock.Advance(7777);
        await slow.Removed.WaitAsync(McpListenRig.Detector);
        await slow.EndedAsync();

        Assert.True(slow.Lifetime.Aborted);
        Assert.Equal((1, 1), (rig.Streams.Count, rig.Budget.Taken));
        lock (readers) Assert.Single(readers, x => x == EventsCoreFixtures.Other);
        await quick.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC4] an opening flush not finished within ProgressWriteTimeout "
                        + "aborts the stream and frees its slot")]
    public async Task A_stalled_opening()
    {
        var entered = new TaskCompletionSource();
        using var rig = new PushRig();
        var call = await rig.StartAsync(new PushAsk(Params())
        {
            Flush = token =>
            {
                entered.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, token);
            },
        });
        await entered.Task.WaitAsync(McpListenRig.Detector);

        rig.Clock.Advance(7777);
        await call.EndedAsync();

        Assert.True(call.Lifetime.Aborted);
        Assert.Equal((0, 0, 0), (call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken));
    }

    private static PollSource Endless(List<string?> readers) => new(read =>
    {
        lock (readers) readers.Add(read.Caller!.UserId);
        return Batch("c", Occurrence("evt", "c"));
    });

    private static Func<CancellationToken, Task> Stalling(TaskCompletionSource entered)
    {
        var stalled = new TaskCompletionSource();
        var writes = 0;
        return token =>
        {
            if (++writes == 1) return Task.CompletedTask;
            entered.TrySetResult();
            return stalled.Task.WaitAsync(token);
        };
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC4] a write the connection refuses ends the stream and frees "
                          + "its slot")]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_failed_write(int failing)
    {
        using var rig = new PushRig();
        var from = await rig.HeadAsync();
        await rig.PublishAsync("evt_1");
        await rig.PublishAsync("evt_2");

        var call = await rig.StartAsync(new PushAsk(Params(from)) { Gate = FailsWhen(write => write == failing) });
        await call.EndedAsync();

        Assert.Equal((failing - 1, 0, 0), (call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken));
    }
}
