using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class ListenHttpTests : IAsyncLifetime
{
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

    public async Task InitializeAsync()
    {
        host = await LoopbackMcpHost.StartAsync(
            services => services
                .AddSingleton<IAuthenticator, SecHeaderAuthenticator>()
                .AddApiLite(options =>
                {
                    options.Mcp.Eras = McpEras.Both;
                    options.Mcp.MaxStreams = 2;
                    options.Mcp.TimeProvider = new ManualTimeProvider();
                }),
            routes => McpEndpoint.Map(
                routes, new("apil96.listen", nameof(Host), _ => new Host()),
                routes.Services.GetRequiredService<ApiLiteOptions>()));
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = Detector };
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC1 AC3] over HTTP the golden acknowledgement comes first and host "
                        + "shutdown ends the stream with the golden complete result")]
    public async Task Acknowledgement_first_and_complete_last()
    {
        using var response = await SendAsync(7, "alice");
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        using var detector = new CancellationTokenSource(Detector);
        var first = await FrameAsync(reader, detector.Token);

        host.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
        var rest = await reader.ReadToEndAsync(detector.Token);

        Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.ToString());
        Assert.Equal(Acknowledged(7), first);
        Assert.Equal(
            "event: message\ndata: {\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{\"resultType\":\"complete\",\"_meta\":{"
            + "\"io.modelcontextprotocol/subscriptionId\":7}}}\n\n",
            rest);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC4] over HTTP the third listen of two slots is refused and the "
                        + "first two still receive a later frame")]
    public async Task The_excess_listen_is_refused()
    {
        var registry = host.Services.GetRequiredService<McpListenRegistry>();
        using var detector = new CancellationTokenSource(Detector);
        var added = registry.NextAdded;
        using var one = await SendAsync(1, "alice");
        var first = await added.WaitAsync(detector.Token);
        added = registry.NextAdded;
        using var two = await SendAsync(2, "bob");
        var second = await added.WaitAsync(detector.Token);

        using var refused = await SendAsync(3, "carol");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal(["5"], refused.Headers.GetValues("Retry-After"));
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":3,"error":{"code":-32000,"message":"Too many open streams"}}""",
            await refused.Content.ReadAsByteArrayAsync());
        foreach (var (response, subscription, id) in new[] { (one, first, 1), (two, second, 2) })
        {
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
            Assert.Equal(Acknowledged(id), await FrameAsync(reader, detector.Token));
            Assert.True(subscription.Send("9"u8.ToArray()));
            Assert.Equal("event: message\ndata: 9\n\n", await FrameAsync(reader, detector.Token));
        }
    }

    [Theory(DisplayName = "[SEC][UC-044] [APIL-96 AC9] over HTTP a listen without an event-stream Accept is 406 and "
                          + "an unauthenticated one 401, and nothing is registered")]
    [InlineData("application/json", "alice", 406)]
    [InlineData("text/event-stream", null, 401)]
    public async Task Refused_before_any_stream(string accept, string? user, int status)
    {
        var registry = host.Services.GetRequiredService<McpListenRegistry>();
        var added = registry.NextAdded;

        using var response = await SendAsync(1, user, accept);

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.False(added.IsCompleted);
        Assert.Empty(registry.Open);
    }

    private Task<HttpResponseMessage> SendAsync(int id, string? user, string accept = "text/event-stream")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                ModernMeta.Complete(
                    $$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"subscriptions/listen","params":{"notifications":"""
                    + """{"toolsListChanged":true}}}"""),
                Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("MCP-Protocol-Version", "2026-07-28");
        request.Headers.Add("Mcp-Method", "subscriptions/listen");
        request.Headers.Add("Accept", accept);
        if (user is not null) request.Headers.Add(SecHeaderAuthenticator.Header, user);
        return client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
    }

    private static string Acknowledged(int id) =>
        "event: message\ndata: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/subscriptions/acknowledged\","
        + "\"params\":{\"_meta\":{\"io.modelcontextprotocol/subscriptionId\":" + id + "},\"notifications\":{"
        + "\"toolsListChanged\":true}}}\n\n";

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
