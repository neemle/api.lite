using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushReviewWriteDeadlineTests
{
    // 803 provenance: APIL-116, pass FULL, round 2.
    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC4] a keep-alive write past ProgressWriteTimeout "
        + "aborts the stream and frees its slot")]
    public async Task Keep_alive_write_observes_progress_deadline()
    {
        using var rig = new PushRig(options =>
        {
            options.KeepAlive = TimeSpan.FromSeconds(1);
            options.EventStreamReadMs = 1000;
        });

        var entered = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var writes = 0;

        var call = await rig.ActiveAsync(
            new PushAsk(PollWire.Params(
                more: "\"heartbeatMs\":30000"))
            {
                Gate = token =>
                {
                    if (Interlocked.Increment(ref writes) == 1)
                    {
                        return Task.CompletedTask;
                    }

                    entered.TrySetResult();

                    return Task.Delay(
                        Timeout.InfiniteTimeSpan,
                        token);
                }
            });

        try
        {
            await rig.Clock.ArmedAsync();
            rig.Clock.Advance(1000);

            await entered.Task.WaitAsync(McpListenRig.Detector);

            rig.Clock.Advance(
                (int)PushClock.WriteLimit.TotalMilliseconds);

            await call.EndedAsync();

            Assert.True(call.Lifetime.Aborted);
            Assert.Equal(0, rig.Budget.Taken);
            Assert.Equal(0, rig.Streams.Count);
        }
        finally
        {
            await call.CloseAsync();
        }
    }
}
