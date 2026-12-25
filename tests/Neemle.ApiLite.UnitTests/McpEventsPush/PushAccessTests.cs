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
        var denying = "";
        using var rig = Checked(asked => asked != denying);
        var call = await rig.ActiveAsync();

        denying = check;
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
        var throwing = "";
        using var rig = Checked(asked => asked == throwing
            ? throw new InvalidOperationException("the check failed")
            : true);
        var call = await rig.ActiveAsync();

        throwing = check;
        await rig.PublishAsync("evt_1");
        await rig.TickAsync();

        await Ends(rig, call);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC3] a denial after the first of a batch of three delivers only "
                        + "the first")]
    public async Task Denied_inside_a_batch()
    {
        var gated = 0;
        using var rig = Checked(asked => asked != "gate" || ++gated <= 2);
        var from = await rig.HeadAsync();
        for (var i = 1; i <= 3; i++) await rig.PublishAsync("evt_" + i);

        var call = await rig.ActiveAsync(new PushAsk(PollRig.Params(from)));

        Assert.Equal("evt_1", await call.EventIdAsync());
        await Ends(rig, call);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC3] the checks are asked before a heartbeat too")]
    public async Task Denied_before_a_heartbeat()
    {
        var denying = "";
        using var rig = Checked(asked => asked != denying, options => options.EventStreamReadMs = 100000);
        var call = await rig.ActiveAsync();

        denying = "gate";
        await rig.TickAsync(30000);

        await Ends(rig, call);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC3] the checks are asked before a later active too")]
    public async Task Denied_before_a_later_active()
    {
        var denying = "";
        using var rig = Checked(asked => asked != denying, options => options.EventRingCapacity = 2);
        var call = await rig.ActiveAsync();

        denying = "permission";
        for (var i = 1; i <= 4; i++) await rig.PublishAsync("evt_" + i);
        await rig.TickAsync();

        await Ends(rig, call);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC3] a terminated frame that cannot be written is not followed by "
                        + "a result")]
    public async Task Terminated_not_written()
    {
        var denying = "";
        using var rig = Checked(asked => asked != denying);
        var writes = 0;
        var call = await rig.ActiveAsync(new PushAsk(PollRig.Params())
        {
            Gate = _ => ++writes == 1 ? Task.CompletedTask : throw new IOException("gone"),
        });

        denying = "gate";
        await rig.PublishAsync("evt_1");
        await rig.TickAsync();
        await call.EndedAsync();

        Assert.Equal((0, 0, 0, 2), (call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken, writes));
    }

    private static PushRig Checked(Func<string, bool> verdict, Action<McpOptions>? configure = null) => new(
        configure,
        services => services
            .AddSingleton<IAuthorizer>(new StubAuthorizer((_, _) => Task.FromResult(verdict("permission"))))
            .AddSingleton<IAdmissionStage>(new StubStage(() => ValueTask.FromResult(verdict("stage")))),
        new McpToolSecurity(McpToolAccess.Permission("events.read"), _ => Task.FromResult(verdict("gate"))));

    private static async Task Ends(PushRig rig, PushCall call)
    {
        await call.TerminatedAsync(Revoked);
        Assert.Equal((0, 0, 0), (call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken));
    }
}
