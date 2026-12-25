using Xunit;
using static Neemle.ApiLite.Tests.PushRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushTypeChangeTests
{
    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC10] a removed or changed type terminates the stream at the next "
                          + "read, followed by the final result")]
    [InlineData("removed", -32023, "NotFound", "{\"kind\":\"event\"}")]
    [InlineData("input", -32026, "Unsupported", "{\"feature\":\"inputSchema\",\"reason\":\"schema_changed\"}")]
    [InlineData("payload", -32026, "Unsupported", "{\"feature\":\"payloadSchema\",\"reason\":\"schema_changed\"}")]
    [InlineData("push", -32026, "Unsupported", "{\"feature\":\"deliveryMode\",\"value\":\"push\"}")]
    public async Task The_type_changes(string change, int code, string message, string data)
    {
        using var rig = new PushRig();
        var call = await rig.ActiveAsync();

        Change(rig, change);
        await rig.TickAsync();

        await call.TerminatedAsync(Terminated(code, message, data));
        Assert.Equal((0, 0), (rig.Streams.Count, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC10] a type removed between reads is terminated instead of the "
                        + "heartbeat")]
    public async Task Removed_before_a_heartbeat()
    {
        using var rig = new PushRig(options => options.EventStreamReadMs = 100000);
        var call = await rig.ActiveAsync();

        Change(rig, "removed");
        await rig.TickAsync(30000);

        await call.TerminatedAsync(Terminated(-32023, "NotFound", "{\"kind\":\"event\"}"));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC10] a changed Security applies from the next delivery")]
    public async Task Security_changes()
    {
        using var rig = new PushRig();
        var call = await rig.ActiveAsync(new PushAsk(PollRig.Params()) { User = null });

        rig.Registry.Apply([McpEventTypeChange.Remove(PollRig.Orders)]);
        rig.Registry.Add(EventsCoreFixtures.Type(
            PollRig.Orders, new McpToolSecurity(McpToolAccess.Authenticated), McpEventDelivery.Push));
        await rig.PublishAsync("evt_1");
        await rig.TickAsync();

        await call.TerminatedAsync(Terminated(-32024, "Forbidden", "{\"reason\":\"Access revoked\"}"));
    }

    private static void Change(PushRig rig, string change)
    {
        rig.Registry.Apply([McpEventTypeChange.Remove(PollRig.Orders)]);
        if (change == "removed") return;
        var type = EventsCoreFixtures.Type(
            PollRig.Orders, delivery: change == "push" ? McpEventDelivery.Poll : McpEventDelivery.Push);
        rig.Registry.Add(type with
        {
            InputSchema = change == "input" ? EventsCoreFixtures.PayloadObject : type.InputSchema,
            PayloadSchema = change == "payload" ? EventsCoreFixtures.InputObject : type.PayloadSchema,
        });
    }
}
