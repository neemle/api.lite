using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProgressAfterResultTests
{
    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC4] a report after the final result writes nothing, and the final "
                        + "frame is the last one")]
    public async Task Nothing_follows_the_final_result()
    {
        var rig = new ProgressSinkRig();
        await rig.Sink.ReportAsync(1);

        await rig.Sink.CompleteAsync(ProgressSinkRig.Answer);
        await rig.Sink.ReportAsync(2);
        await rig.Sink.ReportAsync(3);

        Assert.Equal([ProgressSinkRig.Notification("1"), ProgressSinkRig.Final], rig.Frames);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC4] after the stream is disposed a report is a no-op without an "
                        + "exception")]
    public async Task A_report_after_disposal_is_a_no_op()
    {
        var rig = new ProgressSinkRig();
        await rig.Sink.ReportAsync(1);
        await rig.Sink.CompleteAsync(ProgressSinkRig.Answer);

        await rig.Sink.DisposeAsync();
        await rig.Sink.ReportAsync(9);

        Assert.Equal([ProgressSinkRig.Notification("1"), ProgressSinkRig.Final], rig.Frames);
    }

    [Fact(DisplayName = "[APIL-106 AC2] a call that reported nothing is answered as the ordinary JSON result and the "
                        + "response is left untouched")]
    public async Task A_call_that_reported_nothing_is_plain_json()
    {
        var rig = new ProgressSinkRig();

        var result = await rig.Sink.CompleteAsync(ProgressSinkRig.Answer);

        Assert.Empty(rig.Frames);
        Assert.Empty(rig.Body.Events);
        Assert.Equal(200, rig.Context.Response.StatusCode);
        Assert.NotEqual("text/event-stream", rig.Context.Response.ContentType);
        Assert.NotSame(Microsoft.AspNetCore.Http.Results.Empty, result);
    }
}
