using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal sealed class EventsHttpRig : IAsyncDisposable
{
    internal const string Version = "2026-07-28";

    internal const string Granted = "33333333-3333-3333-3333-333333333333";

    internal const string Plain = "44444444-4444-4444-4444-444444444444";

    private readonly LoopbackMcpHost host;
    private readonly HttpClient client;

    private EventsHttpRig(LoopbackMcpHost host)
    {
        this.host = host;
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
    }

    internal IMcpEventTypeRegistry Registry => host.Services.GetRequiredService<IMcpEventTypeRegistry>();

    internal IMcpEventSource Source => host.Services.GetRequiredService<IMcpEventSource>();

    internal IMcpToolRegistry Tools => host.Services.GetRequiredService<IMcpToolRegistry>();

    internal IServiceProvider Services => host.Services;

    internal Uri BaseAddress => host.BaseAddress;

    internal static async Task<EventsHttpRig> StartAsync(
        bool events, McpEras eras = McpEras.Both, bool authenticated = false, Action<McpOptions>? configure = null,
        Action<IServiceCollection>? services = null)
    {
        var started = await LoopbackMcpHost.StartAsync(
            collection =>
            {
                collection.AddApiLite(options =>
                {
                    options.McpServerName = "events-server";
                    options.Version = "1.0.0";
                    options.Mcp.Events = events;
                    options.Mcp.Eras = eras;
                    options.Mcp.EventDelivery = McpEventDelivery.Poll | McpEventDelivery.Push;
                    configure?.Invoke(options.Mcp);
                });
                if (authenticated) collection.AddSingleton<IAuthenticator, SecHeaderAuthenticator>();
                collection.AddSingleton<IAuthorizer, GrantsOneUser>();
                services?.Invoke(collection);
            },
            app => McpEndpoint.Map(
                app, new("apil108.http", nameof(EventsHttpHost), _ => new EventsHttpHost()),
                app.Services.GetRequiredService<ApiLiteOptions>()));
        return new EventsHttpRig(started);
    }

    internal Task<(int Status, string Body)> ModernAsync(string method, string? user = null) =>
        PostAsync(method, user, Version);

    internal Task<(int Status, string Body)> LegacyAsync(string method, string? user = null) =>
        PostAsync(method, user, null);

    internal Task<(int Status, string Body)> PollAsync(string parameters, string name) =>
        PostAsync("events/poll", null, Version, parameters, name);

    internal async Task PublishAsync(string id, string data = "{}") =>
        await Source.PublishAsync(new McpEventPublication("orders", EventSources.Json(data)) { EventId = id });

    internal static HttpRequestMessage Request(string method, string? parameters, string? version, string? name)
    {
        var body = PollWire.Request(method, parameters);
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                version is null ? body : ModernMeta.Complete(body), Encoding.UTF8, "application/json"),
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
        string method, string? user, string? version, string? parameters = null, string? name = null)
    {
        using var request = Request(method, parameters, version, name);
        if (user is not null) request.Headers.Add(SecHeaderAuthenticator.Header, user);
        using var response = await client.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }

    private sealed class GrantsOneUser : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission) =>
            Task.FromResult(userId == Granted && permission == "events.read");
    }
}
