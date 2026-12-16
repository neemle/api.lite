using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProgressMonotonicTests
{
    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC3] a progress value that does not exceed the last sent one is "
                        + "dropped, never an error")]
    public async Task A_non_increasing_value_is_dropped()
    {
        var rig = new ProgressSinkRig();

        foreach (var value in new[] { 5.0, 5.0, 3.0, 7.0 }) await rig.Sink.ReportAsync(value);

        Assert.Equal([ProgressSinkRig.Notification("5"), ProgressSinkRig.Notification("7")], rig.Frames);
    }

    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 AC3] each value is compared with the LAST value sent, not "
                          + "the first: only a value above it goes")]
    [InlineData("1,5,3", "1,5")]
    [InlineData("5,7,6", "5,7")]
    [InlineData("1,5,5", "1,5")]
    [InlineData("3,2,1", "3")]
    [InlineData("1,2,1.5,2.5", "1,2,2.5")]
    [InlineData("-1,-2,0,-0.5", "-1,0")]
    public async Task A_value_is_compared_with_the_last_one_sent(string reported, string sent)
    {
        var rig = new ProgressSinkRig();

        foreach (var value in reported.Split(',')) await rig.Sink.ReportAsync(double.Parse(value));

        Assert.Equal([.. sent.Split(',').Select(value => ProgressSinkRig.Notification(value))], rig.Frames);
    }

    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 AC3] the first value may be zero, negative or fractional, and "
                          + "each later one must be strictly greater")]
    [InlineData(0.0, "0")]
    [InlineData(-2.0, "-2")]
    [InlineData(0.5, "0.5")]
    public async Task The_first_value_is_never_compared(double first, string written)
    {
        var rig = new ProgressSinkRig();

        await rig.Sink.ReportAsync(first);
        await rig.Sink.ReportAsync(first);

        Assert.Equal([ProgressSinkRig.Notification(written)], rig.Frames);
    }

    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 AC3] a value JSON cannot carry is dropped and does not move the "
                          + "last sent value")]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public async Task A_value_that_is_not_finite_is_dropped(double value)
    {
        var rig = new ProgressSinkRig();

        await rig.Sink.ReportAsync(1);
        await rig.Sink.ReportAsync(value);
        await rig.Sink.ReportAsync(2);

        Assert.Equal([ProgressSinkRig.Notification("1"), ProgressSinkRig.Notification("2")], rig.Frames);
    }
}
