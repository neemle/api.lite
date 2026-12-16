using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProgressAbortTests
{
    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC5] an abort during a streamed call cancels the handler's token, "
                        + "later reports are no-ops without an exception, and the slot is returned")]
    public async Task An_abort_cancels_the_call_and_later_reports_are_no_ops()
    {
        var entered = Signal<bool>();
        var observed = Signal<bool>();
        var late = Signal<Exception?>();
        await using var rig = await ProgressRig.StartAsync(options => options.ProgressMinInterval = TimeSpan.Zero);
        rig.Add("rt.hang", async call =>
        {
            await call.Progress.ReportAsync(1);
            entered.TrySetResult(true);
            await Task.Delay(Timeout.Infinite, call.CancellationToken).ContinueWith(_ => { });
            observed.TrySetResult(call.CancellationToken.IsCancellationRequested);
            late.TrySetResult(await Failure(() => call.Progress.ReportAsync(2)));
            return McpWire.ToolText(call.RpcId, "late");
        });
        using var request = rig.Start(ProgressRig.Call("rt.hang"));

        await entered.Task.WaitAsync(ProgressRig.Detector);
        Assert.Equal(1, rig.Budget.Taken);
        await request.AbortAsync();

        Assert.True(await observed.Task.WaitAsync(ProgressRig.Detector));
        Assert.Null(await late.Task.WaitAsync(ProgressRig.Detector));
        await rig.EndedAsync();
        Assert.Equal(0, rig.Budget.Taken);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC4 AC5] a sink a handler kept past the end of the request is a no-op "
                        + "without an exception")]
    public async Task A_kept_sink_is_inert_after_the_request()
    {
        IMcpProgress? kept = null;
        await using var rig = await ProgressRig.StartAsync(options => options.ProgressMinInterval = TimeSpan.Zero);
        rig.Add("rt.keeps", async call =>
        {
            kept = call.Progress;
            await call.Progress.ReportAsync(1);
            return McpWire.ToolText(call.RpcId, "done");
        });
        var stream = await rig.OpenAsync(ProgressRig.Call("rt.keeps"));
        Assert.Equal(ProgressRig.Notification("\"tok\"", "1"), await stream.NextAsync());
        Assert.Equal(ProgressRig.Result("5", "done"), await stream.NextAsync());
        Assert.Null(await stream.NextAsync());
        await rig.EndedAsync();

        Assert.IsType<McpProgressSink>(kept);
        Assert.Null(await Failure(() => kept!.ReportAsync(2)));
    }

    private static TaskCompletionSource<T> Signal<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task<Exception?> Failure(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception failure)
        {
            return failure;
        }
    }
}
