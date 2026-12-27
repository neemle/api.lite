using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class SseHttpTests : IAsyncLifetime
{
    private const string Modern = "2026-07-28";
    private const string Stream = "test/stream";
    private static readonly TimeSpan Detector = TimeSpan.FromSeconds(10);

    private sealed class Host : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue => [new("echo", "echo", [])];

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments) =>
            Task.FromResult(McpWire.ToolText(id, "echoed"));
    }

    private LoopbackMcpHost host = null!;
    private HttpClient client = null!;
    private Func<McpSseWriter, Task> produce = writer => writer.WriteMessageAsync("{\"n\":1}"u8.ToArray());

    public async Task InitializeAsync()
    {
        host = await LoopbackMcpHost.StartAsync(
            services => services
                .AddSingleton(new McpModernMethodTable(new Dictionary<string, McpModernHandler>
                {
                    [Stream] = call => Task.FromResult(McpSseBody.Result(call.Http, writer => produce(writer))),
                    ["tools/call"] = McpModernToolsCall.HandleAsync,
                }))
                .AddApiLite(options =>
                {
                    options.Mcp.Eras = McpEras.Both;
                    options.Mcp.TimeProvider = new ManualTimeProvider();
                }),
            routes => McpEndpoint.Map(
                routes, new("apil91.sse", nameof(Host), _ => new Host()),
                routes.Services.GetRequiredService<ApiLiteOptions>()));
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = Detector };
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-91 AC1 AC2] over HTTP a stream carries the event-stream headers and "
                      + "the golden frames")]
    public async Task Over_http_a_stream_is_headers_and_frames()
    {
        produce = async writer =>
        {
            await writer.WriteMessageAsync("{\"a\":\"\\ndata: x\"}"u8.ToArray());
            await writer.WriteMessageAsync("{\n\"b\":\"\u2028\"}"u8.ToArray());
            await writer.WriteMessageAsync("3"u8.ToArray());
        };

        using var response = await client.SendAsync(Request(Stream, "text/event-stream"));
        var body = await response.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.ToString());
        Assert.Equal("no-cache", response.Headers.CacheControl!.ToString());
        Assert.Equal(["no"], response.Headers.GetValues("X-Accel-Buffering"));
        Assert.Equal(
            ["Cache-Control", "Content-Type", "Date", "Server", "Transfer-Encoding", "X-Accel-Buffering"],
            response.Headers.Concat(response.Content.Headers).Select(h => h.Key).Order(StringComparer.Ordinal));
        GoldenJson.AssertByteExact(
            "event: message\ndata: {\"a\":\"\\ndata: x\"}\n\n"
            + "event: message\ndata: {\"b\":\"\\u2028\"}\n\n"
            + "event: message\ndata: 3\n\n",
            body);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-91 AC3] over HTTP a stream-needing request is answered 200 or 406 "
                      + "by its Accept")]
    [InlineData("text/event-stream", 200)]
    [InlineData("*/*", 200)]
    [InlineData("text/*", 200)]
    [InlineData("application/json, text/event-stream", 200)]
    [InlineData("TEXT/EVENT-STREAM", 200)]
    [InlineData("text/event-stream;q=0", 406)]
    [InlineData("text/event-stream;q=abc", 406)]
    [InlineData("text/event-stream;q=1abc", 406)]
    [InlineData("text/event-stream;q=0.5.5", 406)]
    [InlineData("text/event-stream;q=1.000", 200)]
    [InlineData("application/json", 406)]
    [InlineData(null, 406)]
    public async Task Over_http_accept_decides_a_stream(string? accept, int status)
    {
        using var response = await client.SendAsync(Request(Stream, accept));

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(
            status == 200 ? "text/event-stream" : "application/json", response.Content.Headers.ContentType!.MediaType);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-91 AC3] over HTTP a request that needs no stream is answered "
                      + "whatever it accepts")]
    [InlineData("application/json")]
    [InlineData("text/event-stream")]
    [InlineData("text/plain;q=0")]
    [InlineData(null)]
    public async Task Over_http_an_ordinary_request_is_never_refused_for_accept(string? accept)
    {
        using var response = await client.SendAsync(Request("tools/call", accept));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.Contains("echoed", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-91 AC4] aborting the client connection cancels the token and the work "
                      + "waiting on it completes")]
    public async Task Aborting_the_connection_cancels_the_work()
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        produce = async writer =>
        {
            await writer.WriteMessageAsync("1"u8.ToArray());
            try
            {
                await Task.Delay(Timeout.Infinite, writer.Closed);
            }
            finally
            {
                cancelled.TrySetResult();
            }
        };
        using var detector = new CancellationTokenSource(Detector);
        using var request = new AbortableClient(host.BaseAddress).Start(Request(Stream, "text/event-stream"));
        using var response = await request.Response.WaitAsync(detector.Token);
        var frame = new byte["event: message\ndata: 1\n\n".Length];
        await (await response.Content.ReadAsStreamAsync()).ReadExactlyAsync(frame, detector.Token);
        Assert.False(cancelled.Task.IsCompleted);

        await request.AbortAsync();

        await cancelled.Task.WaitAsync(detector.Token);
        Assert.Equal("event: message\ndata: 1\n\n", Encoding.UTF8.GetString(frame));
    }

    private static HttpRequestMessage Request(string method, string? accept)
    {
        var parameters = method == "tools/call" ? ",\"params\":{\"name\":\"echo\"}" : "";
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                ModernMeta.Complete($"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"{method}\"{parameters}}}"),
                Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("MCP-Protocol-Version", Modern);
        request.Headers.Add("Mcp-Method", method);
        if (method == "tools/call") request.Headers.Add("Mcp-Name", "echo");
        if (accept is not null) Assert.True(request.Headers.TryAddWithoutValidation("Accept", accept));
        return request;
    }
}
