using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal sealed class DiscoveryRig : IAsyncDisposable
{
    internal const string ModernVersion = "2026-07-28";

    internal const string Discover = "server/discover";

    internal const string List = "tools/list";

    private readonly LoopbackMcpHost host;
    private readonly HttpClient client;

    private DiscoveryRig(LoopbackMcpHost host)
    {
        this.host = host;
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
    }

    internal IServiceProvider Services => host.Services;

    internal IMcpToolRegistry Registry => Services.GetRequiredService<IMcpToolRegistry>();

    internal static async Task<DiscoveryRig> StartAsync(
        ApiLiteMcpHostRegistration registration, McpEras eras = McpEras.Both,
        Action<ApiLiteOptions>? options = null, Action<IServiceCollection>? services = null)
    {
        var started = await LoopbackMcpHost.StartAsync(
            collection =>
            {
                collection.AddApiLite(configured =>
                {
                    LegacyPinHost.Configure(configured);
                    configured.Mcp.Eras = eras;
                    options?.Invoke(configured);
                });
                services?.Invoke(collection);
            },
            app => McpEndpoint.Map(app, registration, app.Services.GetRequiredService<ApiLiteOptions>()));
        return new DiscoveryRig(started);
    }

    internal Task<(int Status, string Body)> ModernAsync(string method, int id = 1) =>
        SendAsync($$"""{"jsonrpc":"2.0","id":{{id}},"method":"{{method}}"}""", method);

    internal Task<(int Status, string Body)> LegacyAsync(string method, int id = 1) =>
        SendAsync($$"""{"jsonrpc":"2.0","id":{{id}},"method":"{{method}}"}""", null);

    internal async Task<(int Status, string Body)> SendAsync(string body, string? modernMethod)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                modernMethod is null ? body : ModernMeta.Complete(body), Encoding.UTF8, "application/json"),
        };
        if (modernMethod is not null)
        {
            request.Headers.Add("MCP-Protocol-Version", ModernVersion);
            request.Headers.Add("Mcp-Method", modernMethod);
        }

        using var response = await client.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }
}
