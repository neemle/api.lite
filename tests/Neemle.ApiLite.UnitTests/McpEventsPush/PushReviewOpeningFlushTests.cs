using System.Threading.Tasks;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushReviewOpeningFlushTests
{
    // 803 provenance: APIL-116, pass FULL, round 2.
    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC4] an opening flush past its deadline "
        + "frees the stream slot")]
    public async Task Opening_flush_deadline_releases_stream_slot()
    {
        using var rig = new PushRig(
            options => options.MaxStreams = 1);

        var entered = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var release = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var call = await rig.StartAsync(
            new PushAsk(Params())
            {
                Flush = token =>
                {
                    entered.TrySetResult();
                    return release.Task.WaitAsync(token);
                }
            });

        try
        {
            await entered.Task.WaitAsync(McpListenRig.Detector);

            Assert.Equal(1, rig.Budget.Taken);

            rig.Clock.Advance(
                (int)PushClock.WriteLimit.TotalMilliseconds);

            await call.EndedAsync();

            Assert.True(call.Lifetime.Aborted);
            Assert.Equal(0, rig.Budget.Taken);
            Assert.Equal(0, rig.Streams.Count);
        }
        finally
        {
            release.TrySetResult();
            call.Lifetime.Disconnect();

            await call.Run.WaitAsync(McpListenRig.Detector);
        }
    }
}
