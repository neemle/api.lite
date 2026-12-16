using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProgressRateTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(100);

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC7] reports inside the interval are coalesced: only time read "
                        + "through McpOptions.TimeProvider lets the next one through")]
    public async Task Reports_faster_than_the_limit_are_coalesced()
    {
        var rig = new ProgressSinkRig(interval: Limit);

        await rig.Sink.ReportAsync(1);
        await rig.Sink.ReportAsync(2);
        await rig.Sink.ReportAsync(3);
        rig.Time.Advance(Limit - TimeSpan.FromMilliseconds(1));
        await rig.Sink.ReportAsync(4);
        rig.Time.Advance(TimeSpan.FromMilliseconds(1));
        await rig.Sink.ReportAsync(5);

        Assert.Equal([ProgressSinkRig.Notification("1"), ProgressSinkRig.Notification("5")], rig.Frames);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC7] the interval runs from the last frame SENT: a dropped report "
                        + "does not restart it")]
    public async Task A_dropped_report_does_not_restart_the_interval()
    {
        var rig = new ProgressSinkRig(interval: Limit);

        await rig.Sink.ReportAsync(1);
        rig.Time.Advance(TimeSpan.FromMilliseconds(60));
        await rig.Sink.ReportAsync(2);
        rig.Time.Advance(TimeSpan.FromMilliseconds(50));
        await rig.Sink.ReportAsync(3);

        Assert.Equal([ProgressSinkRig.Notification("1"), ProgressSinkRig.Notification("3")], rig.Frames);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC7] the final result is never dropped by the limit, even at the "
                        + "same instant as the last progress frame")]
    public async Task The_final_result_is_never_rate_limited()
    {
        var rig = new ProgressSinkRig(interval: Limit);

        await rig.Sink.ReportAsync(1);
        await rig.Sink.CompleteAsync(ProgressSinkRig.Answer);

        Assert.Equal([ProgressSinkRig.Notification("1"), ProgressSinkRig.Final], rig.Frames);
    }

    [Fact(DisplayName = "[APIL-106 AC7] ProgressMinInterval is 100 ms by default, zero turns the limit off, and a "
                        + "negative value is refused")]
    public void The_option_has_a_default_and_a_floor()
    {
        var options = new McpOptions();

        Assert.Equal(Limit, options.ProgressMinInterval);
        options.ProgressMinInterval = TimeSpan.Zero;
        Assert.Equal(TimeSpan.Zero, options.ProgressMinInterval);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.ProgressMinInterval = TimeSpan.FromTicks(-1));
        Assert.Equal(TimeSpan.Zero, options.ProgressMinInterval);
    }
}
