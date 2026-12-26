using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

public sealed class PushReviewLifetimeTests
{
    [Fact]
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
            var finished = await Task.WhenAny(call.Run, Task.Delay(200));
            Assert.Same(call.Run, finished);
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
