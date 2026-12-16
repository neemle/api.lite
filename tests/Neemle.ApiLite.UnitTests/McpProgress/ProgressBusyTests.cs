using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProgressBusyTests
{
    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC7] a report that finds a write in flight is dropped at once: it "
                        + "queues nothing and waits for nothing")]
    public async Task A_report_during_a_write_is_dropped()
    {
        var body = new ProgressGatedBody();
        var rig = new ProgressSinkRig(body);
        var first = rig.Sink.ReportAsync(1);
        await body.Entered.Task.WaitAsync(ProgressRig.Detector);

        var second = rig.Sink.ReportAsync(2);
        var third = rig.Sink.ReportAsync(3);

        Assert.True(second.IsCompletedSuccessfully);
        Assert.True(third.IsCompletedSuccessfully);
        body.Release.SetResult();
        await first;
        Assert.Equal([ProgressSinkRig.Notification("1")], Frames(body));
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC4] the final result waits for a write in flight and is written "
                        + "after it")]
    public async Task The_final_result_follows_a_write_in_flight()
    {
        var body = new ProgressGatedBody();
        var rig = new ProgressSinkRig(body);
        var first = rig.Sink.ReportAsync(1);
        await body.Entered.Task.WaitAsync(ProgressRig.Detector);

        var final = rig.Sink.CompleteAsync(ProgressSinkRig.Answer);

        Assert.False(final.IsCompleted);
        body.Release.SetResult();
        await first;
        await final;
        Assert.Equal([ProgressSinkRig.Notification("1"), ProgressSinkRig.Final], Frames(body));
    }

    private static IReadOnlyList<string> Frames(ProgressGatedBody body) =>
        [.. body.Recorded.Chunks.Select(chunk => System.Text.Encoding.UTF8.GetString(chunk))];
}
