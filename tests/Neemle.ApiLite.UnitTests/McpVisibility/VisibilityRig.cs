using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;

namespace Neemle.ApiLite.Tests;

internal sealed class VisibilityRig : IAsyncDisposable
{
    internal const string ModernVersion = "2026-07-28";

    private readonly LoopbackMcpHost host;
    private readonly HttpClient client;

    private VisibilityRig(LoopbackMcpHost host)
    {
        this.host = host;
        client = host.Client(10);
    }

    internal IMcpToolRegistry Registry => host.Services.GetRequiredService<IMcpToolRegistry>();

    internal static async Task<VisibilityRig> StartAsync(
        ApiLiteMcpHostRegistration registration, Action<ApiLiteOptions>? options = null,
        Action<IServiceCollection>? services = null)
    {
        var started = await LoopbackMcpHost.StartAsync(
            collection =>
            {
                collection.AddApiLite(configured =>
                {
                    LegacyPinHost.Configure(configured);
                    options?.Invoke(configured);
                });
                services?.Invoke(collection);
            },
            app => McpEndpoint.Map(app, registration, app.Services.GetRequiredService<ApiLiteOptions>()));
        return new VisibilityRig(started);
    }

    internal Task<(int Status, string Body)> ModernAsync(string method, string? user) =>
        PostAsync(method, user, ModernVersion);

    internal Task<(int Status, string Body)> LegacyAsync(string method, string? user) =>
        PostAsync(method, user, null);

    internal async Task<(int Status, string Body)> PostAsync(string method, string? user, string? modernVersion)
    {
        var body = $$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}"}""";
        if (modernVersion == ModernVersion) body = ModernMeta.Complete(body);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (modernVersion is not null)
        {
            request.Headers.AddModern(method, modernVersion);
        }

        if (user is not null) request.Headers.Add(SecHeaderAuthenticator.Header, user);
        using var response = await client.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }
}
