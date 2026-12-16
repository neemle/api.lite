using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProgressStallTests
{
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 D8] a progress write that does not finish is cut exactly at "
                        + "ProgressWriteTimeout: the report returns, the call is cancelled, later reports are no-ops")]
    public async Task A_stalled_progress_write_is_cut_at_the_limit()
    {
        var body = new ProgressGatedBody();
        var rig = new ProgressSinkRig(body);
        var report = rig.Sink.ReportAsync(1);
        await body.Entered.Task.WaitAsync(ProgressRig.Detector);

        rig.Time.Advance(ProgressSinkRig.Limit - Tick);
        Assert.False(report.IsCompleted);
        Assert.False(rig.Context.RequestAborted.IsCancellationRequested);
        rig.Time.Advance(Tick);
        await report.WaitAsync(ProgressRig.Detector);

        Assert.True(rig.Context.RequestAborted.IsCancellationRequested);
        Assert.True(rig.Sink.ReportAsync(2).IsCompletedSuccessfully);
        Assert.Empty(body.Recorded.Chunks);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 D9] the deadline runs from BEFORE the write starts: a clock that "
                        + "moves while the write is being entered still cuts it at the limit")]
    public async Task The_deadline_runs_from_before_the_write_starts()
    {
        var body = new ProgressGatedBody();
        var rig = new ProgressSinkRig(body);
        body.OnEntered = () => rig.Time.Advance(ProgressSinkRig.Limit - Tick);

        var report = rig.Sink.ReportAsync(1);
        await body.Entered.Task.WaitAsync(ProgressRig.Detector);
        Assert.False(report.IsCompleted);
        rig.Time.Advance(Tick);
        await report.WaitAsync(ProgressRig.Detector);

        Assert.True(rig.Context.RequestAborted.IsCancellationRequested);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 D10] the write that opens the stream is bound too: a flush that does "
                        + "not finish is cut at the limit and the call is cancelled")]
    public async Task A_stalled_open_is_cut_at_the_limit()
    {
        var body = new ProgressGatedBody(blockedFlushes: 1);
        var rig = new ProgressSinkRig(body);
        var report = rig.Sink.ReportAsync(1);
        await body.Entered.Task.WaitAsync(ProgressRig.Detector);

        rig.Time.Advance(ProgressSinkRig.Limit - Tick);
        Assert.False(report.IsCompleted);
        rig.Time.Advance(Tick);
        await report.WaitAsync(ProgressRig.Detector);

        Assert.True(rig.Context.RequestAborted.IsCancellationRequested);
        Assert.Empty(body.Recorded.Chunks);
    }

    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 D11] the cut happens at the CONFIGURED ProgressWriteTimeout, not at "
                          + "the default: one tick before it nothing is cut, at it the write is cut")]
    [InlineData(3)]
    [InlineData(20)]
    public async Task The_cut_is_at_the_configured_value(int seconds)
    {
        var configured = TimeSpan.FromSeconds(seconds);
        var body = new ProgressGatedBody();
        var rig = new ProgressSinkRig(body, limit: configured);
        var report = rig.Sink.ReportAsync(1);
        await body.Entered.Task.WaitAsync(ProgressRig.Detector);

        rig.Time.Advance(configured - Tick);
        Assert.False(report.IsCompleted);
        Assert.False(rig.Context.RequestAborted.IsCancellationRequested);
        rig.Time.Advance(Tick);
        await report.WaitAsync(ProgressRig.Detector);

        Assert.True(rig.Context.RequestAborted.IsCancellationRequested);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 D11] with a configured limit above the default nothing is cut "
                        + "at the default: a write that finishes just inside the configured limit is kept")]
    public async Task A_larger_configured_limit_is_honoured()
    {
        var configured = TimeSpan.FromSeconds(20);
        var body = new ProgressGatedBody();
        var rig = new ProgressSinkRig(body, limit: configured);
        var report = rig.Sink.ReportAsync(1);
        await body.Entered.Task.WaitAsync(ProgressRig.Detector);

        rig.Time.Advance(configured - Tick);
        body.Release.SetResult();
        await report.WaitAsync(ProgressRig.Detector);

        Assert.False(rig.Context.RequestAborted.IsCancellationRequested);
        Assert.Equal(ProgressSinkRig.Notification("1"), ProgressSinkRig.Text(body.Recorded)[0]);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 D8] a final result write that does not finish is cut at the limit: "
                        + "the connection is aborted and the call ends, never waiting for the reader")]
    public async Task A_stalled_final_write_aborts_the_connection()
    {
        var body = new ProgressGatedBody(passes: 1);
        var rig = new ProgressSinkRig(body);
        await rig.Sink.ReportAsync(1);
        var final = rig.Sink.CompleteAsync(ProgressSinkRig.Answer);
        await body.Entered.Task.WaitAsync(ProgressRig.Detector);

        Assert.False(final.IsCompleted);
        rig.Time.Advance(ProgressSinkRig.Limit);
        var result = await final.WaitAsync(ProgressRig.Detector);

        Assert.Same(Results.Empty, result);
        Assert.True(rig.Lifetime.Aborted);
        Assert.True(rig.Context.RequestAborted.IsCancellationRequested);
        Assert.Equal([ProgressSinkRig.Notification("1")], ProgressSinkRig.Text(body.Recorded));
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 D8] a write that finishes inside the limit is not cut, and the clock "
                        + "running on afterwards cuts nothing")]
    public async Task A_write_inside_the_limit_is_kept()
    {
        var body = new ProgressGatedBody();
        var rig = new ProgressSinkRig(body);
        var report = rig.Sink.ReportAsync(1);
        await body.Entered.Task.WaitAsync(ProgressRig.Detector);

        rig.Time.Advance(ProgressSinkRig.Limit - Tick);
        body.Release.SetResult();
        await report.WaitAsync(ProgressRig.Detector);
        rig.Time.Advance(ProgressSinkRig.Limit * 2);

        Assert.False(rig.Context.RequestAborted.IsCancellationRequested);
        Assert.Equal(ProgressSinkRig.Notification("1"), ProgressSinkRig.Text(body.Recorded)[0]);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 D8] a cancellation callback of the handler that throws when the "
                        + "stalled write is cut does not surface through the sink")]
    public async Task A_throwing_cancellation_callback_is_not_surfaced()
    {
        var body = new ProgressGatedBody();
        var rig = new ProgressSinkRig(body);
        using var registration = rig.Context.RequestAborted.Register(() => throw new InvalidOperationException("x"));
        var report = rig.Sink.ReportAsync(1);
        await body.Entered.Task.WaitAsync(ProgressRig.Detector);

        rig.Time.Advance(ProgressSinkRig.Limit);
        await report.WaitAsync(ProgressRig.Detector);

        Assert.True(rig.Context.RequestAborted.IsCancellationRequested);
    }

    [Fact(DisplayName = "[APIL-106 D8] ProgressWriteTimeout is 10 s by default, must be over zero and fit a timer")]
    public void The_option_has_a_default_and_bounds()
    {
        var options = new McpOptions();

        Assert.Equal(TimeSpan.FromSeconds(10), options.ProgressWriteTimeout);
        options.ProgressWriteTimeout = Tick;
        Assert.Equal(Tick, options.ProgressWriteTimeout);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.ProgressWriteTimeout = TimeSpan.Zero);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.ProgressWriteTimeout = Timeout.InfiniteTimeSpan);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.ProgressWriteTimeout = TimeSpan.MaxValue);
        Assert.Equal(Tick, options.ProgressWriteTimeout);
    }
}
