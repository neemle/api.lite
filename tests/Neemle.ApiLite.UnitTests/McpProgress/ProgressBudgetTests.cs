using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProgressBudgetTests
{
    private const string Refusal =
        """{"jsonrpc":"2.0","id":6,"error":{"code":-32000,"message":"Too many open streams"}}""";

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC9] with MaxStreams reached a progress call is refused 503 with "
                        + "Retry-After before any handler work, a call that asks for no progress is not, and the "
                        + "slot is returned once when the call ends")]
    public async Task The_excess_progress_call_is_refused_before_the_handler()
    {
        var hold = new Hold();
        await using var rig = await ProgressRig.StartAsync(options => options.MaxStreams = 1);
        rig.Add("rt.hold", hold.Handler);
        var first = await rig.OpenAsync(ProgressRig.Call("rt.hold"));
        await hold.Entered.Task.WaitAsync(ProgressRig.Detector);
        Assert.Equal(1, rig.Budget.Taken);

        var refused = await rig.SendAsync(ProgressRig.Call("rt.hold", id: "6"));
        var plain = await rig.SendAsync(ProgressRig.Call(LegacyPinHost.Mid, null, null));

        AssertRefused(refused);
        Assert.Equal(1, hold.Runs);
        Assert.Equal(200, plain.Status);
        hold.Release.SetResult();
        await AssertReturnedAsync(rig, first);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC9] the budget is the ONE accounting of the stream leaves: an open "
                        + "listen stream holds the slot a progress call needs")]
    public async Task A_listen_stream_and_a_progress_call_share_the_budget()
    {
        await using var rig = await ProgressRig.StartAsync(options => options.MaxStreams = 1);
        rig.Add("rt.work", ProgressHandlers.Reports(rig.Time, 1));
        await rig.OpenAsync(McpListenHttpRig.Request("7"));

        var refused = await rig.SendAsync(ProgressRig.Call("rt.work", id: "6"));

        Assert.Equal(503, refused.Status);
        GoldenJson.AssertByteExact(Refusal, refused.Body);
        Assert.Equal(1, rig.Budget.Taken);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC9] residual (OQ-019.15 open): one principal can hold every slot "
                        + "and another principal is then refused")]
    public async Task One_principal_can_hold_every_slot()
    {
        var release = Signal();
        var held = 0;
        var both = Signal();
        await using var rig = await ProgressRig.StartAsync(options => options.MaxStreams = 2, users: true);
        rig.Add("rt.hold", async call =>
        {
            await call.Progress.ReportAsync(1);
            if (Interlocked.Increment(ref held) == 2) both.TrySetResult();
            await release.Task;
            return McpWire.ToolText(call.RpcId, "done");
        });
        await rig.OpenAsync(ProgressRig.Call("rt.hold", user: "alice"));
        await rig.OpenAsync(ProgressRig.Call("rt.hold", user: "alice", id: "7"));
        await both.Task.WaitAsync(ProgressRig.Detector);

        var other = await rig.SendAsync(ProgressRig.Call("rt.hold", user: "bob", id: "6"));

        Assert.Equal(503, other.Status);
        Assert.Equal(2, rig.Budget.Taken);
        release.SetResult();
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static void AssertRefused(WireReply refused)
    {
        Assert.Equal(503, refused.Status);
        Assert.Contains("Retry-After: 5", refused.Headers);
        GoldenJson.AssertByteExact(Refusal, refused.Body);
    }

    private static async Task AssertReturnedAsync(ProgressRig rig, McpListenHttpStream first)
    {
        Assert.Equal(ProgressRig.Notification("\"tok\"", "1"), await first.NextAsync());
        Assert.Equal(ProgressRig.Result("5", "done"), await first.NextAsync());
        for (var request = 0; request < 3; request++) await rig.EndedAsync();
        Assert.Equal(0, rig.Budget.Taken);
        Assert.Equal(200, (await rig.SendAsync(ProgressRig.Call(LegacyPinHost.Mid))).Status);
    }

    private sealed class Hold
    {
        private int runs;

        internal TaskCompletionSource Entered { get; } = Signal();

        internal TaskCompletionSource Release { get; } = Signal();

        internal int Runs => Volatile.Read(ref runs);

        internal Func<McpToolInvocation, Task<string>> Handler => async call =>
        {
            Interlocked.Increment(ref runs);
            await call.Progress.ReportAsync(1);
            Entered.TrySetResult();
            await Release.Task;
            return McpWire.ToolText(call.RpcId, "done");
        };
    }
}
