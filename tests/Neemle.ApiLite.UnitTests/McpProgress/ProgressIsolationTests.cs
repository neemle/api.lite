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
        var tagged = new Tagged();
        await using var rig = await ProgressRig.StartAsync(options => options.ProgressMinInterval = TimeSpan.Zero);
        rig.Registry.Add(McpWiringProbe.Runtime("rt.tagged", tagged.Security, tagged.Handler));
        var opening = new[]
        {
            rig.OpenAsync(ProgressRig.Call("rt.tagged", "\"A\"", id: "5")),
            rig.OpenAsync(ProgressRig.Call("rt.tagged", "\"B\"", id: "6")),
        };
        var (one, two) = (await opening[0], await opening[1]);

        Assert.Equal(Expected("\"A\"", "5"), await ReadAllAsync(one));
        Assert.Equal(Expected("\"B\"", "6"), await ReadAllAsync(two));
    }

    private static string[] Expected(string token, string id) =>
    [
        ProgressRig.Notification(token, "1", null, "first " + id),
        ProgressRig.Notification(token, "2", null, "second " + id),
        ProgressRig.Result(id, "done " + id),
    ];

    private static async Task<IReadOnlyList<string>> ReadAllAsync(McpListenHttpStream stream)
    {
        List<string> frames = [];
        while (await stream.NextAsync() is { } frame) frames.Add(frame);
        return frames;
    }

    private sealed class Tagged
    {
        private readonly TaskCompletionSource begun = Signal();

        private readonly TaskCompletionSource both = Signal();

        private int arrived;

        private int started;

        internal McpToolSecurity Security => new(McpToolAccess.Public, Barrier);

        internal Func<McpToolInvocation, Task<string>> Handler => Report;

        private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

        private async Task<bool> Barrier(McpToolInvocation call)
        {
            if (Interlocked.Increment(ref arrived) == 2) begun.TrySetResult();
            await begun.Task;
            return true;
        }

        private async Task<string> Report(McpToolInvocation call)
        {
            await call.Progress.ReportAsync(1, null, "first " + call.RpcId);
            if (Interlocked.Increment(ref started) == 2) both.TrySetResult();
            await both.Task;
            await call.Progress.ReportAsync(2, null, "second " + call.RpcId);
            return McpWire.ToolText(call.RpcId, "done " + call.RpcId);
        }
    }
}
