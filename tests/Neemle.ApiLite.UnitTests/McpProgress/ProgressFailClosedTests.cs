using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProgressFailClosedTests
{
    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 AC5 D6] a progress write that fails for any reason is no exception "
                          + "for the handler and never costs the tool result: progress stops, the call goes on and "
                          + "the final result frame is still written")]
    [InlineData(nameof(Exception))]
    [InlineData(nameof(InvalidOperationException))]
    [InlineData(nameof(NullReferenceException))]
    [InlineData(nameof(ArgumentException))]
    [InlineData(nameof(ObjectDisposedException))]
    public async Task A_failing_progress_write_never_loses_the_result(string kind)
    {
        var body = new ProgressFailingBody(() => ProgressFailingBody.Of(kind), skip: 0, count: 1);
        var rig = new ProgressSinkRig(body);

        await rig.Sink.ReportAsync(1);
        await rig.Sink.ReportAsync(2);
        var result = await rig.Sink.CompleteAsync(ProgressSinkRig.Answer);

        Assert.False(rig.Context.RequestAborted.IsCancellationRequested);
        Assert.Equal([ProgressSinkRig.Final], ProgressSinkRig.Text(body.Recorded));
        Assert.Same(Results.Empty, result);
        Assert.False(rig.Lifetime.Aborted);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 D6] when the final result cannot be written either the connection is "
                        + "aborted, never closed as if the call had completed, and nothing is thrown")]
    public async Task A_final_frame_that_cannot_be_written_aborts_the_connection()
    {
        var body = new ProgressFailingBody(() => ProgressFailingBody.Of(nameof(Exception)), skip: 3);
        var rig = new ProgressSinkRig(body);
        await rig.Sink.ReportAsync(1);

        var result = await rig.Sink.CompleteAsync(ProgressSinkRig.Answer);

        Assert.True(rig.Lifetime.Aborted);
        Assert.Same(Results.Empty, result);
        Assert.Equal([ProgressSinkRig.Notification("1")], ProgressSinkRig.Text(body.Recorded));
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC5] a write cancelled by the stream itself closes the stream and "
                        + "cancels the call, and nothing is thrown")]
    public async Task A_cancelled_write_closes_the_stream()
    {
        var body = new ProgressFailingBody(() => ProgressFailingBody.Of(nameof(OperationCanceledException)), 0, 1);
        var rig = new ProgressSinkRig(body);

        await rig.Sink.ReportAsync(1);
        var result = await rig.Sink.CompleteAsync(ProgressSinkRig.Answer);

        Assert.True(rig.Context.RequestAborted.IsCancellationRequested);
        Assert.Empty(body.Recorded.Chunks);
        Assert.Same(Results.Empty, result);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC5] when the client has already gone a report writes nothing and "
                        + "throws nothing")]
    public async Task A_report_after_the_client_left_is_a_no_op()
    {
        var rig = new ProgressSinkRig(aborted: new CancellationToken(true));

        await rig.Sink.ReportAsync(1);
        var result = await rig.Sink.CompleteAsync(ProgressSinkRig.Answer);

        Assert.Empty(rig.Body.Chunks);
        Assert.Same(Results.Empty, result);
    }
}
