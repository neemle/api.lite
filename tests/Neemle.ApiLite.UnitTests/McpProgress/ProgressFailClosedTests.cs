using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProgressFailClosedTests
{
    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 AC5] a write that fails for any reason is no exception for the "
                          + "handler: the call is cancelled, nothing more is written and later reports are no-ops")]
    [InlineData(nameof(Exception))]
    [InlineData(nameof(InvalidOperationException))]
    [InlineData(nameof(NullReferenceException))]
    [InlineData(nameof(ArgumentException))]
    [InlineData(nameof(ObjectDisposedException))]
    [InlineData(nameof(OperationCanceledException))]
    public async Task A_failing_write_stops_the_stream_and_throws_nothing(string kind)
    {
        var rig = new ProgressSinkRig(new ProgressFailingBody(() => ProgressFailingBody.Of(kind)));

        await rig.Sink.ReportAsync(1);
        await rig.Sink.ReportAsync(2);
        var result = await rig.Sink.CompleteAsync(ProgressSinkRig.Answer);

        Assert.True(rig.Context.RequestAborted.IsCancellationRequested);
        Assert.Same(Results.Empty, result);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC5] a cancellation callback of the handler that throws does not "
                        + "surface through the sink either")]
    public async Task A_throwing_cancellation_callback_is_not_surfaced()
    {
        var rig = new ProgressSinkRig(new ProgressFailingBody(() => ProgressFailingBody.Of(nameof(Exception))));
        using var registration = rig.Context.RequestAborted.Register(() => throw new InvalidOperationException("x"));

        await rig.Sink.ReportAsync(1);

        Assert.True(rig.Context.RequestAborted.IsCancellationRequested);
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
