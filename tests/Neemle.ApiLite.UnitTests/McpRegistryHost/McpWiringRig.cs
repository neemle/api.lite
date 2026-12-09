using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal sealed class McpWiringRig : IAsyncDisposable
{
    private readonly LoopbackMcpHost host;
    private readonly HttpClient client;
    private readonly string path;

    private McpWiringRig(McpWiringProbe probe, LoopbackMcpHost host, string path)
    {
        Probe = probe;
        this.host = host;
        this.path = path;
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
    }

    internal McpWiringProbe Probe { get; }

    internal IMcpToolRegistry Registry => host.Services.GetRequiredService<IMcpToolRegistry>();

    internal McpIndexCache Cache => host.Services.GetRequiredService<McpIndexCache>();

    internal static async Task<McpWiringRig> StartAsync(
        Action<IServiceCollection>? services = null, Action<ApiLiteOptions>? configure = null)
    {
        var probe = new McpWiringProbe();
        var options = new ApiLiteOptions();
        configure?.Invoke(options);
        var host = await LoopbackMcpHost.StartAsync(
            collection =>
            {
                services?.Invoke(collection);
                collection.AddApiLite();
            },
            app => McpEndpoint.Map(app, probe.Registration, options));
        return new McpWiringRig(probe, host, options.McpPath);
    }

    internal async Task<string> PostAsync(string body)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(path, content);
        Assert.Equal(200, (int)response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    internal Task<string> ListAsync() => PostAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");

    internal async Task<string[]> ListedAsync()
    {
        using var document = JsonDocument.Parse(await ListAsync());
        return
        [
            .. document.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
                .Select(x => x.GetProperty("name").GetString()!),
        ];
    }

    internal Task<string> CallAsync(string name, string arguments = "{}") => PostAsync(
        $$$"""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"{{{name}}}","arguments":{{{arguments}}}}}""");

    internal static string Text(string answer)
    {
        using var document = JsonDocument.Parse(answer);
        return document.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    internal static string Unknown(string name) =>
        $$$"""{"jsonrpc":"2.0","id":3,"error":{"code":-32601,"message":"Unknown MCP tool: {{{name}}}"}}""";

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }
}
