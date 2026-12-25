using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class ProgressHttpTests : IAsyncLifetime
{
    private static readonly TimeSpan Detector = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);

    private sealed class Host : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue => [new("echo", "echo", [])];

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments) =>
            Task.FromResult(McpWire.ToolText(id, "echoed"));
    }

    private readonly ManualTimeProvider time = new();

    private LoopbackMcpHost host = null!;

    private HttpClient client = null!;

    public async Task InitializeAsync()
    {
        host = await LoopbackMcpHost.StartAsync(
            services => services.AddApiLite(options =>
            {
                options.Mcp.Eras = McpEras.Both;
                options.Mcp.TimeProvider = time;
            }),
            routes => McpEndpoint.Map(
                routes, new("apil106.progress", nameof(Host), _ => new Host()),
                routes.Services.GetRequiredService<ApiLiteOptions>()));
        host.Services.GetRequiredService<IMcpToolRegistry>().Add(new McpRuntimeTool(
            new McpToolSpec("rt.work", "reports", []), null, new McpToolSecurity(McpToolAccess.Public), ReportThree));
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = Detector };
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC1 AC10] over the real Kestrel host the whole body is three "
                        + "notifications/progress frames, then ONE result frame with resultType complete")]
    public async Task The_stream_is_three_notifications_and_one_result()
    {
        using var response = await SendAsync("text/event-stream", "\"t-1\"", modern: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.ToString());
        Assert.Equal(
            Frame(Notification("1", "one")) + Frame(Notification("2", "two")) + Frame(Notification("3", "three"))
            + Frame("{\"jsonrpc\":\"2.0\",\"id\":9,\"result\":{\"resultType\":\"complete\",\"content\":"
                    + "[{\"type\":\"text\",\"text\":\"done\"}]}}"),
            await response.Content.ReadAsStringAsync());
    }

    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 AC2 AC10] with no token, no event-stream Accept, or on the legacy "
                          + "era, the answer is the ordinary JSON, byte for byte")]
    [InlineData("text/event-stream", null, true, true)]
    [InlineData(null, "\"t-1\"", true, true)]
    [InlineData("application/json", "\"t-1\"", true, true)]
    [InlineData("text/event-stream", "\"t-1\"", false, false)]
    public async Task Otherwise_the_answer_is_json(string? accept, string? token, bool modern, bool resultType)
    {
        using var response = await SendAsync(accept, token, modern);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith(
            "application/json", response.Content.Headers.ContentType!.ToString(), StringComparison.Ordinal);
        GoldenJson.AssertByteExact(
            "{\"jsonrpc\":\"2.0\",\"id\":9,\"result\":{" + (resultType ? "\"resultType\":\"complete\"," : "")
            + "\"content\":[{\"type\":\"text\",\"text\":\"done\"}]}}",
            await response.Content.ReadAsByteArrayAsync());
    }

    private static string Frame(string json) => "event: message\ndata: " + json + "\n\n";

    private static string Notification(string progress, string message) =>
        "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/progress\",\"params\":{\"progressToken\":\"t-1\","
        + "\"progress\":" + progress + ",\"total\":3,\"message\":\"" + message + "\"}}";

    private async Task<string> ReportThree(McpToolInvocation call)
    {
        foreach (var (value, name) in new[] { (1, "one"), (2, "two"), (3, "three") })
        {
            await call.Progress.ReportAsync(value, 3, name);
            time.Advance(Step);
        }

        return McpWire.ToolText(call.RpcId, "done");
    }

    private Task<HttpResponseMessage> SendAsync(string? accept, string? token, bool modern)
    {
        var meta = token is null ? "" : ",\"_meta\":{\"progressToken\":" + token + "}";
        var body = "{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"tools/call\",\"params\":{\"name\":\"rt.work\","
                   + "\"arguments\":{}" + meta + "}}";
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(modern ? ModernMeta.Complete(body) : body, Encoding.UTF8, "application/json"),
        };
        if (modern)
        {
            request.Headers.Add("MCP-Protocol-Version", "2026-07-28");
            request.Headers.Add("Mcp-Method", "tools/call");
            request.Headers.Add("Mcp-Name", "rt.work");
        }

        if (accept is not null) request.Headers.Add("Accept", accept);
        return client.SendAsync(request);
    }
}
