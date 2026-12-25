using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal sealed class McpListenHttpRig : IAsyncDisposable
{
    private readonly LoopbackMcpHost host;

    private readonly HttpClient client;

    private readonly List<McpListenHttpStream> streams = [];

    private McpListenHttpRig(LoopbackMcpHost host, ManualTimeProvider time)
    {
        this.host = host;
        Time = time;
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = McpListenRig.Detector };
    }

    internal ManualTimeProvider Time { get; }

    internal Uri BaseAddress => host.BaseAddress;

    internal IServiceProvider Services => host.Services;

    internal McpListenRegistry Registry => Services.GetRequiredService<McpListenRegistry>();

    internal McpStreamBudget Budget => Services.GetRequiredService<McpStreamBudget>();

    internal static async Task<McpListenHttpRig> StartAsync(
        Action<McpOptions>? configure = null, Action<IServiceCollection>? services = null)
    {
        var time = new ManualTimeProvider();
        var started = await LoopbackMcpHost.StartAsync(
            collection =>
            {
                collection.AddApiLite(options =>
                {
                    LegacyPinHost.Configure(options);
                    options.Mcp.Eras = McpEras.Both;
                    options.Mcp.TimeProvider = time;
                    configure?.Invoke(options.Mcp);
                });
                services?.Invoke(collection);
            },
            app => McpEndpoint.Map(app, LegacyPinHost.Registration, app.Services.GetRequiredService<ApiLiteOptions>()));
        return new McpListenHttpRig(started, time);
    }

    internal static HttpRequestMessage Request(
        string id = "1", string? accept = "text/event-stream", string? user = null, bool modern = true)
    {
        var call = id.Length == 0 ? "" : "\"id\":" + id + ",";
        var body = "{\"jsonrpc\":\"2.0\"," + call + "\"method\":\"subscriptions/listen\",\"params\":"
                   + McpListenRig.ToolsFilter + "}";
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(modern ? ModernMeta.Complete(body) : body, Encoding.UTF8, "application/json"),
        };
        if (modern)
        {
            request.Headers.Add("MCP-Protocol-Version", "2026-07-28");
            request.Headers.Add("Mcp-Method", "subscriptions/listen");
        }

        if (accept is not null) request.Headers.Add("Accept", accept);
        if (user is not null) request.Headers.Add(SecHeaderAuthenticator.Header, user);
        return request;
    }

    internal Task<HttpResponseMessage> SendAsync(HttpRequestMessage request) =>
        client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

    internal async Task<McpListenHttpStream> OpenAsync(HttpRequestMessage request)
    {
        var added = Registry.NextAdded;
        var response = await SendAsync(request);
        Assert.Equal(200, (int)response.StatusCode);
        var stream = new McpListenHttpStream(response, new StreamReader(await response.Content.ReadAsStreamAsync()));
        streams.Add(stream);
        stream.Subscription = await added.WaitAsync(McpListenRig.Detector);
        return stream;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var stream in streams) stream.Dispose();
        client.Dispose();
        await host.DisposeAsync();
    }
}
