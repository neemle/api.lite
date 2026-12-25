using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Neemle.ApiLite.Tests;

internal sealed class PushHttpRig : IAsyncDisposable, IAdmissionStage
{
    private readonly PushHttpClock clock = new();
    private LoopbackMcpHost host = null!;
    private HttpClient client = null!;

    internal bool Admitting { get; set; } = true;

    internal Uri BaseAddress => host.BaseAddress;

    internal PushHttpClock Clock => clock;

    internal IMcpEventTypeRegistry Types => host.Services.GetRequiredService<IMcpEventTypeRegistry>();

    internal IMcpEventSource Source => host.Services.GetRequiredService<IMcpEventSource>();

    internal McpEventStreams Streams => host.Services.GetRequiredService<McpEventStreams>();

    internal McpStreamBudget Budget => host.Services.GetRequiredService<McpStreamBudget>();

    internal IHostApplicationLifetime Lifetime => host.Services.GetRequiredService<IHostApplicationLifetime>();

    public ValueTask<bool> AdmitAsync(HttpContext ctx) => ValueTask.FromResult(Admitting);

    internal static async Task<PushHttpRig> StartAsync()
    {
        var rig = new PushHttpRig();
        rig.host = await LoopbackMcpHost.StartAsync(
            collection => collection.AddSingleton<IAdmissionStage>(rig).AddApiLite(options =>
            {
                options.McpServerName = "push-server";
                options.Version = "1.0.0";
                options.Mcp.Events = true;
                options.Mcp.EventDelivery = McpEventDelivery.Poll | McpEventDelivery.Push;
                options.Mcp.MaxStreams = 2;
                options.Mcp.EventStreamReadMs = (int)PushHttpClock.ReadEvery.TotalMilliseconds;
                options.Mcp.TimeProvider = rig.clock;
            }),
            app => McpEndpoint.Map(
                app, new("apil116.http", nameof(EventsHttpHost), _ => new EventsHttpHost()),
                app.Services.GetRequiredService<ApiLiteOptions>()));
        rig.client = new HttpClient { BaseAddress = rig.host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
        return rig;
    }

    internal static HttpRequestMessage Request(string parameters, string name, string accept = "text/event-stream")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                $"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"events/stream\",\"params\":{parameters}}}",
                Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("MCP-Protocol-Version", "2026-07-28");
        request.Headers.Add("Mcp-Method", "events/stream");
        request.Headers.Add("Mcp-Name", name);
        request.Headers.Add("Accept", accept);
        return request;
    }

    internal Task<HttpResponseMessage> SendAsync(HttpRequestMessage request) =>
        client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }
}
