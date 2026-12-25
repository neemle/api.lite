using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal sealed class PollHttpRig : IAsyncDisposable
{
    private readonly LoopbackMcpHost host;
    private readonly HttpClient client;

    private PollHttpRig(LoopbackMcpHost host)
    {
        this.host = host;
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
    }

    internal IMcpEventTypeRegistry Types => host.Services.GetRequiredService<IMcpEventTypeRegistry>();

    internal IMcpEventSource Source => host.Services.GetRequiredService<IMcpEventSource>();

    internal IMcpToolRegistry Tools => host.Services.GetRequiredService<IMcpToolRegistry>();

    internal IServiceProvider Services => host.Services;

    internal Uri BaseAddress => host.BaseAddress;

    internal static async Task<PollHttpRig> StartAsync(
        Action<McpOptions>? configure = null, Action<IServiceCollection>? services = null)
    {
        var started = await LoopbackMcpHost.StartAsync(
            collection =>
            {
                services?.Invoke(collection);
                collection.AddApiLite(options =>
                {
                    options.McpServerName = "poll-server";
                    options.Version = "1.0.0";
                    options.Mcp.Events = true;
                    options.Mcp.EventDelivery = McpEventDelivery.Poll | McpEventDelivery.Push;
                    options.Mcp.TimeProvider = new ManualTimeProvider();
                    configure?.Invoke(options.Mcp);
                });
            },
            app => McpEndpoint.Map(
                app, new("apil111.http", nameof(EventsHttpHost), _ => new EventsHttpHost()),
                app.Services.GetRequiredService<ApiLiteOptions>()));
        return new PollHttpRig(started);
    }

    internal Task<(int Status, string Body)> PollAsync(string parameters, string name) =>
        PostAsync("events/poll", parameters, "2026-07-28", name);

    internal Task<(int Status, string Body)> ModernAsync(string method) =>
        PostAsync(method, null, "2026-07-28", null);

    internal Task<(int Status, string Body)> LegacyAsync(string method) => PostAsync(method, null, null, null);

    internal static HttpRequestMessage Request(string method, string? parameters, string? version, string? name)
    {
        var tail = parameters is null ? "" : ",\"params\":" + parameters;
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                $"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"{method}\"{tail}}}", Encoding.UTF8, "application/json"),
        };
        if (version is not null)
        {
            request.Headers.Add("MCP-Protocol-Version", version);
            request.Headers.Add("Mcp-Method", method);
        }

        if (name is not null) request.Headers.Add("Mcp-Name", name);
        return request;
    }

    internal Task<HttpResponseMessage> OpenAsync(HttpRequestMessage request) =>
        client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

    private async Task<(int Status, string Body)> PostAsync(
        string method, string? parameters, string? version, string? name)
    {
        using var request = Request(method, parameters, version, name);
        using var response = await client.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }
}
