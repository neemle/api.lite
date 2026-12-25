using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class PushHttpTests : IAsyncLifetime, IAdmissionStage
{
    private static readonly TimeSpan Detector = TimeSpan.FromSeconds(10);

    private const string Orders = "{\"name\":\"orders\"}";

    private const string McpFinal = "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"resultType\":\"complete\",\"_meta\":{"
                                    + "\"io.modelcontextprotocol/subscriptionId\":1}}}";

    private PollHttpRig rig = null!;

    private int admissions = int.MaxValue;

    private McpEventStreams Streams => rig.Services.GetRequiredService<McpEventStreams>();

    private (int, int) Held => (Streams.Count, rig.Services.GetRequiredService<McpStreamBudget>().Taken);

    public ValueTask<bool> AdmitAsync(HttpContext ctx) =>
        ValueTask.FromResult(Interlocked.Decrement(ref admissions) >= 0);

    public async Task InitializeAsync()
    {
        rig = await PollHttpRig.StartAsync(
            options => options.MaxStreams = 2, services => services.AddSingleton<IAdmissionStage>(this));
        var orders = new McpEventType(
            "orders", "an event", McpEventDelivery.Push, """{"type":"object"}""", """{"type":"object"}""")
        {
            Security = new McpToolSecurity(McpToolAccess.Public),
        };
        rig.Types.Apply(
        [
            McpEventTypeChange.Add(orders),
            McpEventTypeChange.Add(orders with
            {
                Name = "private", Security = new McpToolSecurity(McpToolAccess.Authenticated),
            }),
            McpEventTypeChange.Add(orders with { Name = "polled", Delivery = McpEventDelivery.Poll }),
        ]);
    }

    public Task DisposeAsync() => rig.DisposeAsync().AsTask();

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC1] over HTTP active comes first, the occurrences after the cursor "
                        + "follow in order, and shutdown ends the stream with the final result")]
    public async Task The_stream_over_http()
    {
        using var detector = new CancellationTokenSource(Detector);
        var stored = await PublishThreeAsync();
        var added = Streams.NextAdded;
        using var response = await OpenAsync(stored, "orders");
        await added.WaitAsync(detector.Token);

        rig.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
        var frames = (await response.Content.ReadAsStringAsync(detector.Token)).Split("\n\n");

        Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.ToString());
        Assert.Equal(6, frames.Length);
        Assert.Contains("\"method\":\"notifications/events/active\"", frames[0], StringComparison.Ordinal);
        foreach (var i in Enumerable.Range(1, 3))
            Assert.Contains("\"eventId\":\"evt_" + i + "\"", frames[i], StringComparison.Ordinal);
        Assert.Equal("event: message\ndata: " + McpFinal, frames[4]);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC3] over HTTP a stage that refuses mid-stream, without writing, "
                        + "terminates the stream")]
    public async Task Revoked_over_http()
    {
        using var detector = new CancellationTokenSource(Detector);
        var stored = await PublishThreeAsync();
        admissions = 1;

        using var response = await OpenAsync(stored, "orders");
        var body = await response.Content.ReadAsStringAsync(detector.Token);

        Assert.Contains("\"method\":\"notifications/events/terminated\"", body, StringComparison.Ordinal);
        Assert.Contains("\"code\":-32024", body, StringComparison.Ordinal);
        Assert.DoesNotContain("evt_1", body, StringComparison.Ordinal);
        Assert.Contains("\"resultType\":\"complete\"", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC4] over HTTP the third stream of two slots is 503 -32025")]
    public async Task The_excess_stream_is_refused()
    {
        using var detector = new CancellationTokenSource(Detector);
        var added = Streams.NextAdded;
        using var one = await OpenAsync(Orders, "orders");
        await added.WaitAsync(detector.Token);
        added = Streams.NextAdded;
        using var two = await OpenAsync(Orders, "orders");
        await added.WaitAsync(detector.Token);

        using var refused = await OpenAsync(Orders, "orders");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal(["5"], refused.Headers.GetValues("Retry-After"));
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":1,"error":{"code":-32025,"message":"ResourceExhausted","""
            + "\"data\":{\"limit\":\"streams\",\"max\":2}}}",
            await refused.Content.ReadAsByteArrayAsync());
        Assert.Equal((2, 2), Held);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC5] over HTTP 1000 aborted streams leave no registration and no "
                        + "slot")]
    public async Task A_thousand_aborts()
    {
        var client = new AbortableClient(rig.BaseAddress);

        for (var i = 0; i < 1000; i++)
        {
            using var detector = new CancellationTokenSource(Detector);
            var added = Streams.NextAdded;
            using var message = Request(Orders, "orders", "text/event-stream");
            using var request = client.Start(message);
            var removed = await added.WaitAsync(detector.Token);
            using var response = await request.Response.WaitAsync(detector.Token);
            await request.AbortAsync();
            await removed.WaitAsync(detector.Token);
        }

        Assert.Equal((0, 0), Held);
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
        using var request = Request(parameters, name, accept);

        using var response = await rig.OpenAsync(request);

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.Contains(expected, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal((0, 0), Held);
    }

    private static HttpRequestMessage Request(string parameters, string name, string accept)
    {
        var request = PollHttpRig.Request("events/stream", parameters, "2026-07-28", name);
        request.Headers.Add("Accept", accept);
        return request;
    }

    private async Task<HttpResponseMessage> OpenAsync(string parameters, string name)
    {
        using var request = Request(parameters, name, "text/event-stream");
        return await rig.OpenAsync(request);
    }

    private async Task<string> PublishThreeAsync()
    {
        var from = await rig.Source.ReadAsync(new McpEventRead("orders"));
        for (var i = 1; i <= 3; i++)
            await rig.Source.PublishAsync(
                new McpEventPublication("orders", JsonElement.Parse("{}")) { EventId = "evt_" + i });
        return "{\"name\":\"orders\",\"cursor\":\"" + from.Cursor + "\"}";
    }
}
