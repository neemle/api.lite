using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PushRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushAccessTests
{
    private static readonly string Revoked =
        Terminated(-32024, "Forbidden", "{\"reason\":\"Access revoked\"}");

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC3] once a check denies, the next occurrence is terminated "
                          + "instead of delivered, then the final result and the close")]
    [InlineData("gate")]
    [InlineData("stage")]
    [InlineData("permission")]
    public async Task Denied_before_an_event(string check)
    {
        var checks = new PushChecks();
        using var rig = Checked(checks);
        var call = await rig.ActiveAsync();
        call.Response.Started = true;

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
        var checks = new PushChecks();
        using var rig = Checked(checks);
        var call = await rig.ActiveAsync();
        call.Response.Started = true;

        checks.Throwing = check;
        await rig.PublishAsync("evt_1");
        await rig.TickAsync();

        await Ends(rig, call);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC3] a denial after the first of a batch of three delivers only "
                        + "the first")]
    public async Task Denied_inside_a_batch()
    {
        var checks = new PushChecks { GateAdmits = 2 };
        using var rig = Checked(checks);
        var from = await rig.HeadAsync();
        for (var i = 1; i <= 3; i++) await rig.PublishAsync("evt_" + i);

        var call = await rig.ActiveAsync(new PushAsk(Params(from)));

        Assert.Equal("evt_1", await call.EventIdAsync());
        await Ends(rig, call);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC3] the checks are asked before a heartbeat too")]
    public async Task Denied_before_a_heartbeat()
    {
        var checks = new PushChecks();
        using var rig = Checked(checks, options => options.EventStreamReadMs = 100000);
        var call = await rig.ActiveAsync();

        checks.Denying = "gate";
        await rig.TickAsync(30000);

        await Ends(rig, call);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC3] the checks are asked before a later active too")]
    public async Task Denied_before_a_later_active()
    {
        var checks = new PushChecks();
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
        var checks = new PushChecks();
        using var rig = Checked(checks);
        var writes = 0;
        var call = await rig.ActiveAsync(new PushAsk(Params())
        {
            Gate = _ => ++writes == 1 ? Task.CompletedTask : throw new IOException("gone"),
        });

        checks.Denying = "gate";
        await rig.PublishAsync("evt_1");
        await rig.TickAsync();
        await call.EndedAsync();

        Assert.Equal((0, 0, 0, 2), (call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken, writes));
    }

    private static PushRig Checked(PushChecks checks, Action<McpOptions>? configure = null) => new(
        configure,
        services => services.AddSingleton<IAuthorizer>(checks).AddSingleton<IAdmissionStage>(checks),
        new McpToolSecurity(McpToolAccess.Permission("events.read"), checks.GateAsync));

    private static async Task Ends(PushRig rig, PushCall call)
    {
        Assert.Equal(Revoked, await call.NextAsync());
        Assert.Equal(Completed(), await call.NextAsync());
        await call.EndedAsync();
        await call.Removed.WaitAsync(McpListenRig.Detector);
        Assert.Equal((0, 0, 0), (call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken));
    }
}
