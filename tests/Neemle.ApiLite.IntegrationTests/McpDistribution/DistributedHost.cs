using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Neemle.ApiLite.Tests;

internal sealed class DistributedHost : IAsyncDisposable
{
    internal static readonly TimeSpan Detector = TimeSpan.FromSeconds(10);

    private readonly LoopbackMcpHost host;

    private readonly HttpClient client;

    private DistributedHost(LoopbackMcpHost host)
    {
        this.host = host;
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = Detector };
    }

    internal IMcpToolRegistry Tools => host.Services.GetRequiredService<IMcpToolRegistry>();

    internal McpSignalReceiver Receiver => host.Services.GetRequiredService<McpSignalReceiver>();

    internal static async Task<DistributedHost> StartAsync(
        Action<IServiceCollection> register, TimeProvider? time = null) =>
        new(await LoopbackMcpHost.StartAsync(
            services =>
            {
                register(services);
                services.AddApiLite(options =>
                {
                    options.Mcp.Eras = McpEras.Both;
                    options.Mcp.TimeProvider = time ?? new ManualTimeProvider();
                });
            },
            routes => McpEndpoint.Map(
                routes, new("apil100.distribution", nameof(Host), _ => new Host()),
                routes.Services.GetRequiredService<ApiLiteOptions>())));

    internal static McpRuntimeTool Tool() => new(
        new McpToolSpec("apil100_runtime", "added at run time", []), null,
        new McpToolSecurity(McpToolAccess.Public), _ => Task.FromResult("{}"));

    internal static string Notification(int id) =>
        "event: message\ndata: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/tools/list_changed\",\"params\":{"
        + "\"_meta\":{\"io.modelcontextprotocol/subscriptionId\":" + id + "}}}\n\n";

    internal static string Completed(int id) =>
        "event: message\ndata: {\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":";

    internal async Task<HttpResponseMessage> PostAsync(string method, string parameters = "{}")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                ModernMeta.Complete($$$"""{"jsonrpc":"2.0","id":1,"method":"{{{method}}}","params":{{{parameters}}}}"""),
                Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("MCP-Protocol-Version", "2026-07-28");
        request.Headers.Add("Mcp-Method", method);
        request.Headers.Add("Accept", method == "subscriptions/listen" ? "text/event-stream" : "application/json");
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
    }

    internal async Task<string> AnswerAsync(string method)
    {
        using var response = await PostAsync(method);
        return await response.Content.ReadAsStringAsync();
    }

    internal async Task<StreamReader> ListenAsync()
    {
        var response = await PostAsync("subscriptions/listen", """{"notifications":{"toolsListChanged":true}}""");
        response.EnsureSuccessStatusCode();
        return new StreamReader(await response.Content.ReadAsStreamAsync());
    }

    internal static async Task<string> FrameAsync(StreamReader reader)
    {
        using var detector = new CancellationTokenSource(Detector);
        var frame = new StringBuilder();
        while (await reader.ReadLineAsync(detector.Token) is { } line)
        {
            frame.Append(line).Append('\n');
            if (line.Length == 0) break;
        }

        return frame.ToString();
    }

    internal async Task<string> EndAsync(StreamReader reader)
    {
        using var detector = new CancellationTokenSource(Detector);
        host.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
        return await reader.ReadToEndAsync(detector.Token);
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }

    private sealed class Host : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue => [new("echo", "echo", [])];

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments) =>
            Task.FromResult(McpWire.ToolText(id, "echoed"));
    }
}
