using Xunit;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PollHeaderTests
{
    private const string Missing = "Missing or invalid header: Mcp-Name";
    private const string Mismatch = "Header does not match the request body: Mcp-Name";

    private const string Call = """{"jsonrpc":"2.0","id":1,"method":"events/poll","params":{"name":"orders"}}""";

    private const string Notification = """{"jsonrpc":"2.0","method":"events/poll","params":{"name":"orders"}}""";

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC10] a modern events/poll whose Mcp-Name header is missing, empty, "
                          + "repeated or differs from params.name answers 400 -32020")]
    [InlineData(new string[0], Missing, "null")]
    [InlineData(new[] { "" }, Missing, "null")]
    [InlineData(new[] { "orders", "orders" }, Missing, "null")]
    [InlineData(new[] { "Orders" }, Mismatch, "1")]
    [InlineData(new[] { "refunds" }, Mismatch, "1")]
    public async Task The_name_header(string[] names, string message, string id)
    {
        using var rig = new PollRig();

        var reply = await RouteAsync(rig, Call, names);

        Assert.Equal(400, reply.Status);
        GoldenJson.AssertByteExact(Failure(-32020, message).Replace("\"id\":1", "\"id\":" + id), reply.Body);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC10] an events/poll sent without an id and with no or a wrong "
                          + "Mcp-Name is refused with 400, not accepted with 202")]
    [InlineData(new string[0], Missing)]
    [InlineData(new[] { "refunds" }, Mismatch)]
    public async Task A_notification_keeps_the_refusal(string[] names, string message)
    {
        using var rig = new PollRig();

        var reply = await RouteAsync(rig, Notification, names);

        Assert.Equal(400, reply.Status);
        GoldenJson.AssertByteExact(Failure(-32020, message).Replace("\"id\":1", "\"id\":null"), reply.Body);
    }

    [Fact(DisplayName = "[UC-045] [APIL-111 AC10] a matching Mcp-Name reaches events/poll, and its notification is "
                        + "accepted with 202")]
    public async Task A_matching_header()
    {
        using var rig = new PollRig();

        var reply = await RouteAsync(rig, Call, ["orders"]);
        var notified = await RouteAsync(rig, Notification, ["orders"]);

        Assert.Equal(200, reply.Status);
        Assert.Contains("\"resultType\":\"complete\"", reply.Body, StringComparison.Ordinal);
        Assert.Equal((202, ""), (notified.Status, notified.Body));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC10] with Events off events/poll is an unknown method whatever its "
                          + "header says")]
    [InlineData(new object[] { new string[0] })]
    [InlineData(new object[] { new[] { "refunds" } })]
    public async Task Off_is_an_unknown_method(string[] names)
    {
        using var rig = new PollRig(options => options.Events = false);

        var reply = await RouteAsync(rig, Call, names);

        Assert.Equal(404, reply.Status);
        GoldenJson.AssertByteExact(Failure(-32601, "Method not found: events/poll"), reply.Body);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC10] on a legacy-only host the handler answers -32601")]
    public async Task A_legacy_only_host()
    {
        using var rig = new PollRig(options => options.Eras = McpEras.Legacy);

        var reply = await rig.PollAsync(Params());

        Assert.Equal(404, reply.Status);
        GoldenJson.AssertByteExact(Failure(-32601, "Method not found: events/poll"), reply.Body);
    }

    [Fact(DisplayName = "[UC-045] [APIL-111 AC10] where Events is offered a method that carries no name needs no "
                        + "Mcp-Name")]
    public async Task Another_method_needs_no_name()
    {
        using var rig = new PollRig();

        var reply = await EraRig.NamedAsync(
            rig.Services, "events/list", McpEventsList.HandleAsync, McpDispatch.Request("events/list", null), []);

        Assert.Equal(200, reply.Status);
    }

    private static Task<EraAnswer> RouteAsync(PollRig rig, string body, string[] names) =>
        EraRig.NamedAsync(rig.Services, McpEventsPoll.Method, McpEventsPoll.HandleAsync, body, names);
}
