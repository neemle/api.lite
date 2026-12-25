using Xunit;
using static Neemle.ApiLite.Tests.PushRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushIsolationTests
{
    private const string RegionA = "{\"region\":\"a\"}";
    private const string RegionB = "{\"region\":\"b\"}";

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC8] a stream of arguments A receives no occurrence of arguments B, "
                        + "both directions, for two principals")]
    public async Task Arguments_isolate()
    {
        using var rig = new PushRig();
        var a = await rig.ActiveAsync(new PushAsk(PollRig.Params(more: "\"arguments\":" + RegionA)));
        var b = await rig.ActiveAsync(
            new PushAsk(PollRig.Params(more: "\"arguments\":" + RegionB)) { User = EventsCoreFixtures.Other });
        await rig.Clock.ArmedAsync();
        await rig.Clock.ArmedAsync();

        await rig.PublishAsync("evt_b", arguments: RegionB);
        await rig.PublishAsync("evt_none");
        await rig.PublishAsync("evt_a", arguments: RegionA);
        rig.Clock.Advance(1000);
        var first = (await a.EventIdAsync(), await b.EventIdAsync());
        await rig.Clock.ArmedAsync();
        await rig.Clock.ArmedAsync();

        Assert.Equal(("evt_a", "evt_b"), first);
        Assert.Equal((0, 0), (a.Sink.Unread, b.Sink.Unread));
        await a.CloseAsync();
        await b.CloseAsync();
    }
}
