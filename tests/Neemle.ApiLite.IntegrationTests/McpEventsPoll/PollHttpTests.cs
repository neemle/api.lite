using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class PollHttpTests : IAsyncLifetime
{
    private const string Head = """{"jsonrpc":"2.0","id":1,"result":{"resultType":"complete","events":[""";

    private const string At = ""","name":"orders","timestamp":"2026-01-01T00:00:00+00:00","data":""";

    private PollHttpRig rig = null!;

    public async Task InitializeAsync()
    {
        rig = await PollHttpRig.StartAsync();
        rig.Types.Apply(
        [
            McpEventTypeChange.Add(Type("orders", McpToolAccess.Public)),
            McpEventTypeChange.Add(Type("private", McpToolAccess.Authenticated)),
            McpEventTypeChange.Add(Type("pushed", McpToolAccess.Public) with { Delivery = McpEventDelivery.Push }),
        ]);
    }

    public Task DisposeAsync() => rig.DisposeAsync().AsTask();

    [Fact(DisplayName = "[UC-045] [APIL-111 AC1] over HTTP a poll after three publications answers the golden JSON")]
    public async Task The_poll_over_http_is_the_golden()
    {
        var from = await CursorAsync();
        for (var i = 1; i <= 3; i++) await PublishAsync("evt_" + i, "{\"n\":" + i + "}");

        var reply = await rig.PollAsync(Params("orders", from), "orders");

        Assert.Equal(200, reply.Status);
        var cursor = Result(reply.Body).GetProperty("cursor").GetString();
        var events = string.Join(",", Enumerable.Range(1, 3)
            .Select(i => "{\"eventId\":\"evt_" + i + "\"" + At + "{\"n\":" + i + "}}"));
        GoldenJson.AssertByteExact(
            Head + events + "],\"cursor\":\"" + cursor + "\",\"truncated\":false,\"hasMore\":false,"
            + "\"nextPollMs\":30000}}",
            reply.Body);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC3] over HTTP each refusal of events/poll has its code")]
    [InlineData("nothing", "{\"name\":\"nothing\"}", -32023, "NotFound")]
    [InlineData("private", "{\"name\":\"private\"}", -32024, "Forbidden")]
    [InlineData("orders", "{\"name\":\"orders\",\"arguments\":[]}", -32602,
        "Invalid params: arguments is not an object")]
    [InlineData("orders", "{\"name\":\"orders\",\"arguments\":{\"a\":1,\"a\":2}}", -32602,
        "Invalid params: arguments holds a member name twice")]
    [InlineData("orders", "{\"name\":\"orders\",\"cursor\":\"AAAA\"}", -32602, "Invalid params: cursor")]
    [InlineData("orders", "{\"name\":\"orders\",\"arguments\":{\"a\":\"\\ud800\"}}", -32700, "Parse error")]
    public async Task Refusals_over_http(string name, string parameters, int code, string message)
    {
        var reply = await rig.PollAsync(parameters, name);

        Assert.Equal(200, reply.Status);
        using var document = JsonDocument.Parse(reply.Body);
        var error = document.RootElement.GetProperty("error");
        Assert.Equal((code, message), (error.GetProperty("code").GetInt32(), error.GetProperty("message").GetString()));
    }

    [Fact(DisplayName = "[UC-045] [APIL-111 AC3] over HTTP a type without Poll answers -32026 with the delivery mode")]
    public async Task No_poll_over_http()
    {
        var reply = await rig.PollAsync("{\"name\":\"pushed\"}", "pushed");

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":1,"error":{"code":-32026,"message":"Unsupported","""
            + "\"data\":{\"feature\":\"deliveryMode\",\"value\":\"poll\"}}}",
            reply.Body);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC10] over HTTP a differing Mcp-Name answers 400 -32020, and the "
                        + "legacy era does not know events/poll")]
    public async Task The_header_and_the_legacy_era()
    {
        var mismatch = await rig.PollAsync("{\"name\":\"orders\"}", "pushed");
        var legacy = await rig.LegacyAsync("events/poll");

        Assert.Equal(400, mismatch.Status);
        Assert.Contains("\"code\":-32020", mismatch.Body, StringComparison.Ordinal);
        Assert.Contains("\"code\":-32601", legacy.Body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[UC-045] [APIL-111 AC15] over HTTP data nested 61, 62 and 64 levels is polled with 200")]
    [InlineData(61)]
    [InlineData(62)]
    [InlineData(64)]
    public async Task Deep_data_over_http(int levels)
    {
        var from = await CursorAsync();
        await PublishAsync("evt_1", Nested(levels));

        var reply = await rig.PollAsync(Params("orders", from), "orders");

        Assert.Equal(200, reply.Status);
        Assert.Contains("\"data\":" + Nested(levels) + "}]", reply.Body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC12] over HTTP what is accepted at the depth bounds is listed, and "
                        + "what is past them is refused and leaves the lists answering 200")]
    public async Task Listing_depth_over_http()
    {
        rig.Types.Add(Type("deep", McpToolAccess.Public) with { PayloadSchema = Nested(61) });
        rig.Tools.Add(Tool("deep_output", Nested(61), null));
        rig.Tools.Add(Tool("deep_argument", null, "\"a\":" + Nested(58)));

        var deeper = Type("deeper", McpToolAccess.Public) with { InputSchema = Nested(62) };
        Exception?[] refusals =
        [
            Record.Exception(() => rig.Types.Add(deeper)),
            Record.Exception(() => rig.Tools.Add(Tool("deeper_output", Nested(62), null))),
            Record.Exception(() => rig.Tools.Add(Tool("deeper_argument", null, "\"a\":" + Nested(59)))),
        ];
        var events = await rig.ModernAsync("events/list");
        var modern = await rig.ModernAsync("tools/list");
        var legacy = await rig.LegacyAsync("tools/list");

        Assert.Equal((200, 200, 200), (events.Status, modern.Status, legacy.Status));
        Assert.All(refusals, refused => Assert.IsType<McpRegistryException>(refused));
        Assert.Contains("\"name\":\"deep\"", events.Body, StringComparison.Ordinal);
        Assert.All(new[] { modern.Body, legacy.Body }, body =>
        {
            Assert.Contains("\"deep_output\"", body, StringComparison.Ordinal);
            Assert.Contains("\"deep_argument\"", body, StringComparison.Ordinal);
        });
    }

    private static string Nested(int levels) =>
        string.Concat(Enumerable.Repeat("{\"a\":", levels - 1)) + "{}" + new string('}', levels - 1);

    private static McpEventType Type(string name, McpToolAccess access) =>
        new(name, "an event", McpEventDelivery.Poll, """{"type":"object"}""", """{"type":"object"}""")
        {
            Security = new McpToolSecurity(access),
        };

    private static McpRuntimeTool Tool(string name, string? output, string? argument)
    {
        McpToolArgumentSpec[] args = argument is null ? [] : [new("arg", "object", false, null, Schema: argument)];
        return new McpRuntimeTool(
            new McpToolSpec(name, "a tool", args), output, new McpToolSecurity(McpToolAccess.Public),
            call => Task.FromResult(McpWire.ToolText(call.RpcId, "ran")));
    }

    private static string Params(string name, string cursor) =>
        "{\"name\":\"" + name + "\",\"cursor\":\"" + cursor + "\"}";

    private static JsonElement Result(string body)
    {
        using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 128 });
        return document.RootElement.GetProperty("result").Clone();
    }

    private async Task<string> CursorAsync()
    {
        var reply = await rig.PollAsync("{\"name\":\"orders\",\"cursor\":null}", "orders");
        return Result(reply.Body).GetProperty("cursor").GetString()!;
    }

    private async Task PublishAsync(string id, string data)
    {
        using var document = JsonDocument.Parse(data);
        await rig.Source.PublishAsync(new McpEventPublication("orders", document.RootElement) { EventId = id });
    }
}
