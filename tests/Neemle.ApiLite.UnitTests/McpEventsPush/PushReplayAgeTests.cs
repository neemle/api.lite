using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;
using static Neemle.ApiLite.Tests.PushRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushReplayAgeTests
{
    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC11] while the replay pages on, maxAgeMs grows by the time the "
                          + "stream has been open, up to EventMaxAgeMsBound")]
    [InlineData(10000, 6000)]
    [InlineData(3000, 3000)]
    public async Task The_limit_of_a_later_page(int bound, int later)
    {
        var reads = 0;
        var source = new PollSource(_ => ++reads == 1
            ? new McpEventBatch([Occurrence("evt_1", "c1")], "c1", false, true)
            : Batch("c2", Occurrence("evt_2", "c2")));
        using var rig = new PushRig(
            options => options.EventMaxAgeMsBound = bound,
            services => services.AddSingleton<IMcpEventSource>(source));
        var writes = 0;
        var call = await rig.ActiveAsync(new PushAsk(Params("c0", "\"maxAgeMs\":1000"))
        {
            Gate = _ =>
            {
                if (++writes == 2) rig.Clock.Advance(5000);
                return Task.CompletedTask;
            },
        });

        Assert.Equal("evt_1", await call.EventIdAsync());
        Assert.Equal("evt_2", await call.EventIdAsync());

        Assert.Equal(
            new TimeSpan?[] { TimeSpan.FromMilliseconds(1000), TimeSpan.FromMilliseconds(later) },
            source.Reads.Select(x => x.MaxAge));
        await call.CloseAsync();
    }
}
