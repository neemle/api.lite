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
        var arrived = 0;
        var started = 0;
        var begun = Signal();
        var both = Signal();
        await using var rig = await ProgressRig.StartAsync(options => options.ProgressMinInterval = TimeSpan.Zero);
        var security = new McpToolSecurity(McpToolAccess.Public, async _ =>
        {
            if (Interlocked.Increment(ref arrived) == 2) begun.TrySetResult();
            await begun.Task;
            return true;
        });
        rig.Registry.Add(McpWiringProbe.Runtime("rt.tagged", security, async call =>
        {
            await call.Progress.ReportAsync(1, null, "first " + call.RpcId);
            if (Interlocked.Increment(ref started) == 2) both.TrySetResult();
            await both.Task;
            await call.Progress.ReportAsync(2, null, "second " + call.RpcId);
            return McpWire.ToolText(call.RpcId, "done " + call.RpcId);
        }));
        var opening = new[]
        {
            rig.OpenAsync(ProgressRig.Call("rt.tagged", "\"A\"", id: "5")),
            rig.OpenAsync(ProgressRig.Call("rt.tagged", "\"B\"", id: "6")),
        };
        var (one, two) = (await opening[0], await opening[1]);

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

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task<IReadOnlyList<string>> ReadAllAsync(McpListenHttpStream stream)
    {
        List<string> frames = [];
        while (await stream.NextAsync() is { } frame) frames.Add(frame);
        return frames;
    }
}
