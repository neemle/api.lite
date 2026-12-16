using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProgressStreamTests
{
    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC1] over the real Kestrel host a handler that reports three values "
                        + "is answered with three notifications/progress frames, the token echoed, then ONE final "
                        + "result frame with resultType complete, then the stream ends")]
    public async Task Three_reports_then_one_result()
    {
        await using var rig = await ProgressRig.StartAsync();
        rig.Add("rt.work", ProgressHandlers.Reports(rig.Time, 1, 2, 3));

        var stream = await rig.OpenAsync(ProgressRig.Call("rt.work"));

        Assert.Equal("text/event-stream", stream.Response.Content.Headers.ContentType!.ToString());
        Assert.Equal(ProgressRig.Notification("\"tok\"", "1", "3", "step 1"), await stream.NextAsync());
        Assert.Equal(ProgressRig.Notification("\"tok\"", "2", "3", "step 2"), await stream.NextAsync());
        Assert.Equal(ProgressRig.Notification("\"tok\"", "3", "3", "step 3"), await stream.NextAsync());
        Assert.Equal(ProgressRig.Result("5", "done"), await stream.NextAsync());
        Assert.Null(await stream.NextAsync());
    }

    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 AC1] a string or a number token is echoed in every frame exactly "
                          + "as the client wrote it")]
    [InlineData("\"tok\"")]
    [InlineData("42")]
    [InlineData("\"a\\u00e9\"")]
    public async Task The_token_is_echoed_as_written(string token)
    {
        await using var rig = await ProgressRig.StartAsync();
        rig.Add("rt.work", ProgressHandlers.Reports(rig.Time, 1, 2));

        var stream = await rig.OpenAsync(ProgressRig.Call("rt.work", token));

        Assert.Equal(ProgressRig.Notification(token, "1", "3", "step 1"), await stream.NextAsync());
        Assert.Equal(ProgressRig.Notification(token, "2", "3", "step 2"), await stream.NextAsync());
        Assert.Equal(ProgressRig.Result("5", "done"), await stream.NextAsync());
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC1] the stream is flushed as written, is not cached or buffered by "
                        + "a proxy, and no session header is set")]
    public async Task The_stream_headers_are_those_of_an_event_stream()
    {
        await using var rig = await ProgressRig.StartAsync();
        rig.Add("rt.work", ProgressHandlers.Reports(rig.Time, 1));

        var stream = await rig.OpenAsync(ProgressRig.Call("rt.work"));

        Assert.Equal(200, (int)stream.Response.StatusCode);
        Assert.Equal(["no-cache"], stream.Response.Headers.GetValues("Cache-Control"));
        Assert.Equal(["no"], stream.Response.Headers.GetValues("X-Accel-Buffering"));
        Assert.DoesNotContain(
            stream.Response.Headers, header => header.Key.Contains("session", StringComparison.OrdinalIgnoreCase));
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC1] a handler that fails after it reported ends the stream with the "
                        + "tool error as the one final frame")]
    public async Task A_failure_after_progress_is_the_final_frame()
    {
        await using var rig = await ProgressRig.StartAsync();
        rig.Add("rt.fails", async call =>
        {
            await call.Progress.ReportAsync(1);
            throw new InvalidOperationException("secret detail");
        });

        var stream = await rig.OpenAsync(ProgressRig.Call("rt.fails"));

        Assert.Equal(ProgressRig.Notification("\"tok\"", "1"), await stream.NextAsync());
        var final = await stream.NextAsync();
        Assert.Contains("\"resultType\":\"complete\"", final, StringComparison.Ordinal);
        Assert.Contains("Tool execution failed", final, StringComparison.Ordinal);
        Assert.DoesNotContain("secret detail", final, StringComparison.Ordinal);
        Assert.Null(await stream.NextAsync());
    }
}
