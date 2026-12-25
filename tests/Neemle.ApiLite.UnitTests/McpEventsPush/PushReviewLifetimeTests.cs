using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushReviewLifetimeTests
{
    // 803 provenance: APIL-116, pass FULL, round 1.
    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC5] shutdown cancels the first read and releases the slot")]
    public async Task Shutdown_cancels_the_first_read_and_releases_the_slot()
    {
        var source = new PushHangingSource(0);
        using var rig = new PushRig(
            options => options.MaxStreams = 1,
            services => services.AddSingleton<IMcpEventSource>(source));
        var call = await rig.StartAsync(new PushAsk(Params()));
        await source.Hanging.Task.WaitAsync(McpListenRig.Detector);

        try
        {
            await rig.Stopping.CancelAsync();
            await call.Run.WaitAsync(McpListenRig.Detector);
            Assert.Equal(0, rig.Budget.Taken);
        }
        finally
        {
            call.Lifetime.Disconnect();
            try { await call.Run; }
            catch (OperationCanceledException) { }
        }
    }
}
