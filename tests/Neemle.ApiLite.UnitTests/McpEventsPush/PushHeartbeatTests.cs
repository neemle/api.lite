using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;
using static Neemle.ApiLite.Tests.PushRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushHeartbeatTests
{
    [Theory(DisplayName = "[UC-045] [APIL-116 AC2] the granted heartbeatMs is the asked or configured one held "
                          + "between the bounds")]
    [InlineData("999", 1000)]
    [InlineData("1000", 1000)]
    [InlineData("60000", 60000)]
    [InlineData("60001", 60000)]
    [InlineData(null, 30000)]
    [InlineData("null", 30000)]
    [InlineData("0", 1000)]
    [InlineData("-5", 1000)]
    [InlineData("9223372036854775807", 60000)]
    [InlineData("-9223372036854775808", 1000)]
    public async Task The_grant(string? asked, int granted)
    {
        using var rig = new PushRig();
        var head = await rig.HeadAsync();

        var beat = asked is null ? "" : "\"heartbeatMs\":" + asked;

        var call = await rig.OpenAsync(new PushAsk(Params(more: beat)));

        Assert.Equal(Active(head, heartbeat: granted), await call.NextAsync());
        await call.CloseAsync();
    }

    [Theory(DisplayName = "[UC-045] [APIL-116 AC2] the configured default and bounds decide the grant, also when "
                          + "the least is over the most")]
    [InlineData(5000, 1000, 60000, 5000)]
    [InlineData(5000, 8000, 60000, 8000)]
    [InlineData(5000, 9000, 4000, 4000)]
    public async Task The_configured_bounds(int heartbeat, int least, int most, int granted)
    {
        using var rig = new PushRig(options =>
        {
            options.EventHeartbeatMs = heartbeat;
            options.EventHeartbeatMinMs = least;
            options.EventHeartbeatMaxMs = most;
        });
        var call = await rig.OpenAsync();

        Assert.Equal(granted, (await call.ParamsAsync("active")).GetProperty("heartbeatMs").GetInt32());
        await call.CloseAsync();
    }

    [Theory(DisplayName = "[UC-045] [APIL-116 AC2] a heartbeatMs that is no 64-bit integer is -32602 naming it")]
    [InlineData("\"1000\"")]
    [InlineData("1.5")]
    [InlineData("99999999999999999999")]
    public async Task A_bad_heartbeat(string asked)
    {
        using var rig = new PushRig();

        var call = await rig.StartAsync(new PushAsk(Params(more: "\"heartbeatMs\":" + asked)));

        Assert.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-32602,\"message\":\"Invalid params: heartbeatMs\"}}",
            await call.RefusedAsync());
        Assert.Equal(0, rig.Budget.Taken);
    }

    [Fact(DisplayName = "[UC-045] [APIL-116 AC2] a heartbeat comes at the interval and not a millisecond before, "
                        + "and again after another interval")]
    public async Task The_interval()
    {
        using var rig = new PushRig(options => options.EventStreamReadMs = 100000);
        var head = await rig.HeadAsync();
        var call = await rig.ActiveAsync(new PushAsk(Params(more: "\"heartbeatMs\":2000")));
        var expected = Notification("heartbeat", "\"cursor\":\"" + head + "\"");

        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(2000, await rig.Clock.ArmedAsync());
            rig.Clock.Advance(1999);
            Assert.Equal(0, call.Sink.Unread);
            rig.Clock.Advance(1);
            Assert.Equal(expected, await call.NextAsync());
        }

        await call.CloseAsync();
    }

    [Fact(DisplayName = "[UC-045] [APIL-116 AC2] an event restarts the heartbeat interval")]
    public async Task An_event_restarts_the_interval()
    {
        using var rig = new PushRig(options => options.EventStreamReadMs = 1500);
        var call = await rig.ActiveAsync(new PushAsk(Params(more: "\"heartbeatMs\":2000")));
        var published = await rig.PublishAsync("evt_1");

        await rig.TickAsync(1500);
        var first = await call.EventIdAsync();
        await rig.TickAsync(1500);
        var due = await rig.Clock.ArmedAsync();
        var early = call.Sink.Unread;
        rig.Clock.Advance(due);

        Assert.Equal(("evt_1", 500, 0), (first, due, early));
        Assert.Equal(published.Cursor, (await call.ParamsAsync("heartbeat")).GetProperty("cursor").GetString());
        await call.CloseAsync();
    }
}
