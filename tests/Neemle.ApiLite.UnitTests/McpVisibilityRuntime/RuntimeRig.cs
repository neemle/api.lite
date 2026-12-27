using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal sealed class RuntimeRig : IAsyncDisposable
{
    private const string ModernVersion = "2026-07-28";

    private readonly LoopbackMcpHost host;
    private readonly HttpClient client;

    private RuntimeRig(LoopbackMcpHost host)
    {
        this.host = host;
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
    }

    internal IMcpToolRegistry Registry => host.Services.GetRequiredService<IMcpToolRegistry>();

    internal static async Task<RuntimeRig> StartAsync(
        ApiLiteMcpHostRegistration registration, Action<IServiceCollection>? services = null)
    {
        var started = await LoopbackMcpHost.StartAsync(
            collection =>
            {
                collection.AddApiLite(LegacyPinHost.Configure);
                services?.Invoke(collection);
            },
            app => McpEndpoint.Map(app, registration, app.Services.GetRequiredService<ApiLiteOptions>()));
        return new RuntimeRig(started);
    }

    internal Task<RuntimeReply> ListAsync(bool modern, string? user) =>
        SendAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", "tools/list", null, modern, user);

    internal Task<RuntimeReply> ModernAsync(string method, string? user) =>
        SendAsync($$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}"}""", method, null, true, user);

    internal Task<RuntimeReply> CallAsync(bool modern, string? user, string tool, string arguments = "{}") =>
        SendAsync(
            $$$"""
            {"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}
            """,
            "tools/call", tool, modern, user);

    private async Task<RuntimeReply> SendAsync(string body, string method, string? tool, bool modern, string? user)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                modern ? ModernMeta.Complete(body) : body, Encoding.UTF8, "application/json"),
        };
        if (modern)
        {
            request.Headers.Add("MCP-Protocol-Version", ModernVersion);
            request.Headers.Add("Mcp-Method", method);
            if (tool is not null) request.Headers.Add("Mcp-Name", tool);
        }

        if (user is not null) request.Headers.Add(SecHeaderAuthenticator.Header, user);
        using var response = await client.SendAsync(request);
        return new RuntimeReply((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }
}
