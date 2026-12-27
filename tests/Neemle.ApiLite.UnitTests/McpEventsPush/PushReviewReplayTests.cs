using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushReviewReplayTests
{
    // 803 provenance: APIL-116, pass FULL, round 2.
    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] an occurrence published while the replay "
        + "pages on is not aged out")]
    public async Task Live_occurrence_does_not_expire_during_replay()
    {
        using var rig = new PushRig(options =>
        {
            options.EventMaxEventsBound = 1;
            options.EventMaxAgeMsBound = 10000;
            options.EventStreamReadMs = 1000;
        });

        var from = await rig.HeadAsync();

        await rig.PublishAsync("evt_history_1");
        await rig.PublishAsync("evt_history_2");

        var entered = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var release = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var writes = 0;

        var call = await rig.ActiveAsync(
            new PushAsk(Params(
                from,
                "\"maxAgeMs\":1000"))
            {
                Gate = token =>
                {
                    if (Interlocked.Increment(ref writes) != 2)
                    {
                        return Task.CompletedTask;
                    }

                    entered.TrySetResult();

                    return release.Task.WaitAsync(token);
                }
            });

        try
        {
            await entered.Task.WaitAsync(McpListenRig.Detector);

            var live = await rig.PublishAsync("evt_live");

            rig.Clock.Advance(1001);

            release.TrySetResult();

            Assert.Equal(
                "evt_history_1",
                await call.EventIdAsync());

            for (var i = 0; i < 5; i++)
            {
                using var frame = JsonDocument.Parse(
                    await call.NextAsync());

                var root = frame.RootElement;
                var method = root.GetProperty("method").GetString();
                var parameters = root.GetProperty("params");

                if (method == "notifications/events/active")
                {
                    Assert.NotEqual(
                        live.Cursor,
                        parameters.GetProperty("cursor").GetString());

                    continue;
                }

                Assert.Equal(
                    "notifications/events/event",
                    method);

                if (parameters.GetProperty("eventId").GetString()
                    == "evt_live")
                {
                    return;
                }
            }

            Assert.Fail("The live occurrence was not delivered.");
        }
        finally
        {
            release.TrySetResult();

            await call.CloseAsync();
        }
    }
}
