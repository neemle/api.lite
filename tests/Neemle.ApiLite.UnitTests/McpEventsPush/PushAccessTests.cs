using System.Runtime.CompilerServices;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;
using static Neemle.ApiLite.Tests.PushRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushAccessTests
{
    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC3] once a check denies, the next occurrence is terminated "
                          + "instead of delivered, then the final result and the close")]
    [InlineData("gate")]
    [InlineData("stage")]
    [InlineData("permission")]
    public async Task Denied_before_an_event(string check)
    {
        var checks = new McpChecks();
        using var rig = Checked(checks);
        var call = await rig.ActiveAsync();

        checks.Denying = check;
        await rig.PublishAsync("evt_1");
        await rig.TickAsync();

        await Ends(rig, call);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC3] a check that throws mid-stream refuses")]
    [InlineData("gate")]
    [InlineData("stage")]
    [InlineData("permission")]
    public async Task A_throwing_check(string check)
    {
        var checks = new McpChecks();
        using var rig = Checked(checks);
        var call = await rig.ActiveAsync();

        checks.Throwing = check;
        await rig.PublishAsync("evt_1");
        await rig.TickAsync();

        await Ends(rig, call);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC3] a denial after the first of a batch of three delivers only "
                        + "the first")]
    public async Task Denied_inside_a_batch()
    {
        using var rig = Checked(new McpChecks { GateAdmits = 2 });
        var from = await rig.HeadAsync();
        for (var i = 1; i <= 3; i++) await rig.PublishAsync("evt_" + i);

        var call = await rig.ActiveAsync(new PushAsk(Params(from)));

        Assert.Equal("evt_1", await call.EventIdAsync());
        await Ends(rig, call);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC3] the checks are asked before a heartbeat too")]
    public async Task Denied_before_a_heartbeat()
    {
        var checks = new McpChecks();
        using var rig = Checked(checks, options => options.EventStreamReadMs = 100000);
        var call = await rig.ActiveAsync();

        checks.Denying = "gate";
        await rig.TickAsync(30000);

        await Ends(rig, call);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC3] the checks are asked before a later active too")]
    public async Task Denied_before_a_later_active()
    {
        var checks = new McpChecks();
        using var rig = Checked(checks, options => options.EventRingCapacity = 2);
        var call = await rig.ActiveAsync();

        checks.Denying = "permission";
        for (var i = 1; i <= 4; i++) await rig.PublishAsync("evt_" + i);
        await rig.TickAsync();

        await Ends(rig, call);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC3] a terminated frame that cannot be written is not followed by "
                        + "a result")]
    public async Task Terminated_not_written()
    {
        var checks = new McpChecks();
        using var rig = Checked(checks);
        var writes = new StrongBox<int>();
        var call = await rig.ActiveAsync(new PushAsk(Params()) { Gate = FailsWhen(write => write > 1, writes) });

        checks.Denying = "gate";
        await rig.PublishAsync("evt_1");
        await rig.TickAsync();
        await call.EndedAsync();

        Assert.Equal((0, 0, 0, 2), (call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken, writes.Value));
    }

    private static PushRig Checked(McpChecks checks, Action<McpOptions>? configure = null) => new(
        configure, services => checks.Into(services), checks.Security(McpToolAccess.Permission("events.read")));

    private static async Task Ends(PushRig rig, PushCall call)
    {
        await call.TerminatedAsync(Revoked);
        Assert.Equal((0, 0, 0), (call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken));
    }
}
