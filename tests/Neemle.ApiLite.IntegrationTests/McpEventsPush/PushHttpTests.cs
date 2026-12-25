using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class PushHttpTests : IAsyncLifetime
{
    private static readonly TimeSpan Detector = TimeSpan.FromSeconds(10);

    private const string Orders = "{\"name\":\"orders\"}";

    private PushHttpRig rig = null!;

    public async Task InitializeAsync()
    {
        rig = await PushHttpRig.StartAsync();
        rig.Types.Apply(
        [
            McpEventTypeChange.Add(Type("orders", McpToolAccess.Public)),
            McpEventTypeChange.Add(Type("private", McpToolAccess.Authenticated)),
            McpEventTypeChange.Add(Type("polled", McpToolAccess.Public) with { Delivery = McpEventDelivery.Poll }),
        ]);
    }

    public Task DisposeAsync() => rig.DisposeAsync().AsTask();

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC1] over HTTP active comes first, later occurrences follow after a "
                        + "read interval, and shutdown ends the stream with the final result")]
    public async Task The_stream_over_http()
    {
        using var detector = new CancellationTokenSource(Detector);
        using var response = await rig.SendAsync(PushHttpRig.Request(Orders, "orders"));
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        var active = await FrameAsync(reader, detector.Token);
        for (var i = 1; i <= 3; i++) await PublishAsync("evt_" + i);

        await rig.Clock.TickAsync(detector.Token);
        var ids = new List<string>();
        for (var i = 1; i <= 3; i++) ids.Add(await EventIdAsync(reader, detector.Token));
        rig.Lifetime.StopApplication();
        var rest = await reader.ReadToEndAsync(detector.Token);

        Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.ToString());
        Assert.Contains("\"method\":\"notifications/events/active\"", active, StringComparison.Ordinal);
        Assert.Equal(["evt_1", "evt_2", "evt_3"], ids);
        Assert.Equal(
            "event: message\ndata: {\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"resultType\":\"complete\",\"_meta\":{"
            + "\"io.modelcontextprotocol/subscriptionId\":1}}}\n\n",
            rest);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC3] over HTTP a stage that refuses mid-stream, without writing, "
                        + "terminates the stream")]
    public async Task Revoked_over_http()
    {
        using var detector = new CancellationTokenSource(Detector);
        using var response = await rig.SendAsync(PushHttpRig.Request(Orders, "orders"));
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        await FrameAsync(reader, detector.Token);

        rig.Admitting = false;
        await PublishAsync("evt_1");
        await rig.Clock.TickAsync(detector.Token);
        var terminated = await FrameAsync(reader, detector.Token);
        var rest = await reader.ReadToEndAsync(detector.Token);

        Assert.Contains("\"method\":\"notifications/events/terminated\"", terminated, StringComparison.Ordinal);
        Assert.Contains("\"code\":-32024", terminated, StringComparison.Ordinal);
        Assert.DoesNotContain("evt_1", terminated + rest, StringComparison.Ordinal);
        Assert.Contains("\"resultType\":\"complete\"", rest, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC4] over HTTP the third stream of two slots is 503 -32025")]
    public async Task The_excess_stream_is_refused()
    {
        using var detector = new CancellationTokenSource(Detector);
        var added = rig.Streams.NextAdded;
        using var one = await rig.SendAsync(PushHttpRig.Request(Orders, "orders"));
        await added.WaitAsync(detector.Token);
        added = rig.Streams.NextAdded;
        using var two = await rig.SendAsync(PushHttpRig.Request(Orders, "orders"));
        await added.WaitAsync(detector.Token);

        using var refused = await rig.SendAsync(PushHttpRig.Request(Orders, "orders"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal(["5"], refused.Headers.GetValues("Retry-After"));
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":1,"error":{"code":-32025,"message":"ResourceExhausted","""
            + "\"data\":{\"limit\":\"streams\",\"max\":2}}}",
            await refused.Content.ReadAsByteArrayAsync());
        Assert.Equal((2, 2), (rig.Streams.Count, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC5] over HTTP 1000 aborted streams leave no registration and no "
                        + "slot")]
    public async Task A_thousand_aborts()
    {
        var client = new AbortableClient(rig.BaseAddress);

        for (var i = 0; i < 1000; i++)
        {
            using var detector = new CancellationTokenSource(Detector);
            var added = rig.Streams.NextAdded;
            using var message = PushHttpRig.Request(Orders, "orders");
            using var request = client.Start(message);
            var removed = await added.WaitAsync(detector.Token);
            using var response = await request.Response.WaitAsync(detector.Token);
            await request.AbortAsync();
            await removed.WaitAsync(detector.Token);
        }

        Assert.Equal((0, 0), (rig.Streams.Count, rig.Budget.Taken));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC6] over HTTP each refusal comes before any frame and keeps no "
                          + "slot")]
    [InlineData(Orders, "orders", "application/json", 406, "text/event-stream")]
    [InlineData(Orders, "private", "text/event-stream", 400, "-32020")]
    [InlineData("{\"name\":\"nothing\"}", "nothing", "text/event-stream", 200, "-32023")]
    [InlineData("{\"name\":\"private\"}", "private", "text/event-stream", 200, "-32024")]
    [InlineData("{\"name\":\"polled\"}", "polled", "text/event-stream", 200, "-32026")]
    [InlineData("{\"name\":\"orders\",\"heartbeatMs\":\"1\"}", "orders", "text/event-stream", 200, "-32602")]
    [InlineData("{\"name\":\"orders\",\"cursor\":\"AAAA\"}", "orders", "text/event-stream", 200, "-32602")]
    public async Task Refusals_over_http(string parameters, string name, string accept, int status, string expected)
    {
        using var response = await rig.SendAsync(PushHttpRig.Request(parameters, name, accept));

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.Contains(expected, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal((0, 0), (rig.Streams.Count, rig.Budget.Taken));
    }

    private static McpEventType Type(string name, McpToolAccess access) =>
        new(name, "an event", McpEventDelivery.Push, """{"type":"object"}""", """{"type":"object"}""")
        {
            Security = new McpToolSecurity(access),
        };

    private async Task PublishAsync(string id)
    {
        using var document = JsonDocument.Parse("{}");
        await rig.Source.PublishAsync(new McpEventPublication("orders", document.RootElement) { EventId = id });
    }

    private static async Task<string> EventIdAsync(StreamReader reader, CancellationToken token)
    {
        var frame = await FrameAsync(reader, token);
        using var document = JsonDocument.Parse(frame["event: message\ndata: ".Length..]);
        return document.RootElement.GetProperty("params").GetProperty("eventId").GetString()!;
    }

    private static async Task<string> FrameAsync(StreamReader reader, CancellationToken token)
    {
        var frame = new StringBuilder();
        while (await reader.ReadLineAsync(token) is { } line)
        {
            frame.Append(line).Append('\n');
            if (line.Length == 0) break;
        }

        return frame.ToString();
    }
}
