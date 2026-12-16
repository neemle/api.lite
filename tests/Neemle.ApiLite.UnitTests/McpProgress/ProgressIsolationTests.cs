using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProgressIsolationTests
{
    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC6] two concurrent calls with distinct tokens each get only their "
                        + "own progress frames: nothing is delivered to the other request's stream")]
    public async Task Frames_appear_only_on_the_stream_of_their_request()
    {
        var started = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var rig = await ProgressRig.StartAsync(options => options.ProgressMinInterval = TimeSpan.Zero);
        rig.Add("rt.tagged", async call =>
        {
            await call.Progress.ReportAsync(1, null, "first " + call.RpcId);
            if (Interlocked.Increment(ref started) == 2) both.TrySetResult();
            await both.Task;
            await call.Progress.ReportAsync(2, null, "second " + call.RpcId);
            return McpWire.ToolText(call.RpcId, "done " + call.RpcId);
        });
        var one = await rig.OpenAsync(ProgressRig.Call("rt.tagged", "\"A\"", id: "5"));
        var two = await rig.OpenAsync(ProgressRig.Call("rt.tagged", "\"B\"", id: "6"));

        Assert.Equal(
            [
                ProgressRig.Notification("\"A\"", "1", null, "first 5"),
                ProgressRig.Notification("\"A\"", "2", null, "second 5"),
                ProgressRig.Result("5", "done 5"),
            ],
            await ReadAllAsync(one));
        Assert.Equal(
            [
                ProgressRig.Notification("\"B\"", "1", null, "first 6"),
                ProgressRig.Notification("\"B\"", "2", null, "second 6"),
                ProgressRig.Result("6", "done 6"),
            ],
            await ReadAllAsync(two));
    }

    private static async Task<IReadOnlyList<string>> ReadAllAsync(McpListenHttpStream stream)
    {
        List<string> frames = [];
        while (await stream.NextAsync() is { } frame) frames.Add(frame);
        return frames;
    }
}
