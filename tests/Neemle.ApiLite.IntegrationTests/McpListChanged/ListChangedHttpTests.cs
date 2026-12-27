using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class ListChangedHttpTests : IAsyncLifetime
{
    private static readonly TimeSpan Detector = TimeSpan.FromSeconds(10);

    private const string Notification =
        "event: message\ndata: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/tools/list_changed\",\"params\":{"
        + "\"_meta\":{\"io.modelcontextprotocol/subscriptionId\":1}}}\n\n";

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
            services => services.AddApiLite(options =>
            {
                options.Mcp.Eras = McpEras.Both;
                options.Mcp.TimeProvider = new ManualTimeProvider();
            }),
            routes => McpEndpoint.Map(
                routes, new("apil98.listchanged", nameof(Host), _ => new Host()),
                routes.Services.GetRequiredService<ApiLiteOptions>()));
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = Detector };
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-98 AC1 AC2 AC4] over HTTP each registry mutation and a host signal "
                        + "write one golden list_changed on the opted-in stream and nothing on the other")]
    public async Task Mutations_reach_the_opted_in_stream()
    {
        using var detector = new CancellationTokenSource(Detector);
        using var opted = await ListenAsync(1, """{"toolsListChanged":true}""");
        using var silent = await ListenAsync(2, "{}");
        using var reader = new StreamReader(await opted.Content.ReadAsStreamAsync());
        using var other = new StreamReader(await silent.Content.ReadAsStreamAsync());
        Assert.Contains("acknowledged", await FrameAsync(reader, detector.Token), StringComparison.Ordinal);
        Assert.Contains("acknowledged", await FrameAsync(other, detector.Token), StringComparison.Ordinal);
        var tools = host.Services.GetRequiredService<IMcpToolRegistry>();

        foreach (var change in Changes(tools))
        {
            change();
            Assert.Equal(Notification, await FrameAsync(reader, detector.Token));
        }

        host.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
        Assert.StartsWith(Completed(1), await reader.ReadToEndAsync(detector.Token), StringComparison.Ordinal);
        Assert.StartsWith(Completed(2), await other.ReadToEndAsync(detector.Token), StringComparison.Ordinal);
    }

    private Action[] Changes(IMcpToolRegistry tools) =>
    [
        () => tools.Add(Tool("runtime")),
        () => tools.Replace(Tool("changed")),
        () => tools.Remove("apil98_runtime"),
        () => host.Services.GetRequiredService<IMcpChangeSignal>().Publish(McpSignalKind.ToolsChanged),
    ];

    private static McpRuntimeTool Tool(string description) => new(
        new McpToolSpec("apil98_runtime", description, []), null, new McpToolSecurity(McpToolAccess.Public),
        _ => Task.FromResult("{}"));

    private async Task<HttpResponseMessage> ListenAsync(int id, string filter)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                ModernMeta.Complete(
                    $$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"subscriptions/listen","params":{"notifications":"""
                    + filter + "}}"),
                Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("MCP-Protocol-Version", "2026-07-28");
        request.Headers.Add("Mcp-Method", "subscriptions/listen");
        request.Headers.Add("Accept", "text/event-stream");
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
    }

    private static string Completed(int id) =>
        "event: message\ndata: {\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":";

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
