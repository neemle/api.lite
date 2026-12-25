using Microsoft.AspNetCore.Http;
using Xunit;
using static Neemle.ApiLite.Tests.EventsListRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventsListChangedOfferTests
{
    private const string Extension = "\"extensions\":{\"io.modelcontextprotocol/events\":{}}";

    private const string Declared = "\"extensions\":{\"io.modelcontextprotocol/events\":{\"listChanged\":true}}";

    private static async Task AcknowledgedAsync(EventsListRig rig, string parameters, string honoured)
    {
        var call = await rig.OpenAsync(parameters, honoured);
        await call.CloseAsync();
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-167 AC3] eventsListChanged is acknowledged only where the events "
                          + "methods are offered and the signal is accepted")]
    [InlineData("offered", EventsHonoured)]
    [InlineData("typed", EventsHonoured)]
    [InlineData("off", "{}")]
    [InlineData("no-types", "{}")]
    [InlineData("no-signal", "{}")]
    [InlineData("refused", "{}")]
    public async Task The_acknowledgement(string host, string honoured)
    {
        using var rig = new EventsListRig(
            options => options.Events = host != "off",
            signal: host == "refused" ? new RefusingSignal() : null,
            change: host switch { "no-types" => WithoutTypes, "no-signal" => WithoutSignal, _ => null });
        if (host == "typed") rig.Add("orders");

        await AcknowledgedAsync(rig, Events, honoured);
    }

    [Fact(DisplayName = "[UC-045] [APIL-167 AC3] a host without a tool registry still honours the events member")]
    public async Task No_tool_registry()
    {
        using var rig = new EventsListRig(change: WithoutTools);

        await AcknowledgedAsync(rig, Both, EventsHonoured);
    }

    [Theory(DisplayName = "[UC-045] [APIL-167 AC3] only true opts in: false, null and an absent member do not")]
    [InlineData("""{"notifications":{"eventsListChanged":false}}""")]
    [InlineData("""{"notifications":{"eventsListChanged":null}}""")]
    [InlineData("""{"notifications":{}}""")]
    [InlineData("""{"notifications":null}""")]
    [InlineData("""{"notifications":{"toolsListChanged":null}}""")]
    [InlineData("{}")]
    public async Task Not_opted_in(string parameters)
    {
        using var rig = new EventsListRig();

        await AcknowledgedAsync(rig, parameters, "{}");
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-167 AC3] a value that is not a boolean, and a repeated member, are "
                          + "refused and open no stream")]
    [InlineData("""{"notifications":{"eventsListChanged":1}}""", 400,
        "Invalid params: eventsListChanged is not a boolean")]
    [InlineData("""{"notifications":{"eventsListChanged":"true"}}""", 400,
        "Invalid params: eventsListChanged is not a boolean")]
    [InlineData("""{"notifications":{"eventsListChanged":{}}}""", 400,
        "Invalid params: eventsListChanged is not a boolean")]
    [InlineData("""{"notifications":{"eventsListChanged":true,"eventsListChanged":true}}""", 400,
        "Invalid params: eventsListChanged")]
    public async Task Refused(string parameters, int status, string message)
    {
        using var rig = new EventsListRig();
        var context = new DefaultHttpContext { RequestServices = rig.Services };
        context.Request.Headers.Accept = "text/event-stream";

        var reply = await McpDispatch.CallAsync(
            context, PollWire.Request("subscriptions/listen", parameters), null);

        Assert.Equal(status, reply.Status);
        GoldenJson.AssertByteExact(PollWire.Failure(-32602, message), reply.Body);
        Assert.Empty(rig.Registry.Open);
    }

    [Theory(DisplayName = "[UC-040] [APIL-167 AC7] server/discover declares the events listChanged when the signal is "
                          + "accepted, and not otherwise")]
    [InlineData("offered", Declared)]
    [InlineData("no-tools", Declared)]
    [InlineData("no-signal", Extension)]
    [InlineData("refused", Extension)]
    public async Task Discover(string host, string extensions)
    {
        using var rig = new EventsListRig(
            signal: host == "refused" ? new RefusingSignal() : null,
            change: host switch { "no-tools" => WithoutTools, "no-signal" => WithoutSignal, _ => null });

        Assert.Contains(extensions, await rig.DiscoverAsync(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[UC-040] [APIL-167 AC7] while the subscription is being asked no listChanged is declared, "
                          + "and an answer that could declare one is not cached")]
    [InlineData(true, true, "\"ttlMs\":0,")]
    [InlineData(true, false, "\"ttlMs\":0,")]
    [InlineData(false, false, "\"ttlMs\":60000,")]
    public async Task A_pending_subscription(bool events, bool tools, string ttl)
    {
        var signal = new HeldSignal();
        using var rig = new EventsListRig(
            options => options.Events = events, signal: signal, change: tools ? null : WithoutTools);
        try
        {
            var pending = rig.DiscoverAsync();
            using var detector = new CancellationTokenSource(McpListenRig.Detector);
            while (!pending.IsCompleted)
            {
                rig.Time.Advance(TimeSpan.FromSeconds(1));
                await Task.Delay(1, detector.Token);
            }

            var answer = await pending;
            Assert.Contains(ttl, answer, StringComparison.Ordinal);
            Assert.Equal(events, answer.Contains(Extension, StringComparison.Ordinal));
            Assert.DoesNotContain("listChanged", answer, StringComparison.Ordinal);
        }
        finally
        {
            signal.Release.Set();
        }
    }
}
