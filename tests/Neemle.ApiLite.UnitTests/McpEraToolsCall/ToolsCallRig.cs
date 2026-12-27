using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

// The real pipeline on the Kestrel loopback host: POST /mcp reaches McpEndpoint, the era router, the REAL method table
// and the host exactly as an application's request does. A modern request carries the three headers APIL-86 requires.
internal sealed class ToolsCallRig : IAsyncDisposable
{
    internal const string ModernVersion = "2026-07-28";

    internal static readonly TimeSpan Detector = TimeSpan.FromSeconds(10);

    private readonly LoopbackMcpHost host;
    private readonly HttpClient client;

    private ToolsCallRig(LoopbackMcpHost host, StrongBox<int> parses)
    {
        this.host = host;
        Parses = parses;
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = Detector };
    }

    // The request body parses of the last request (the seam McpEraParseOnce uses).
    internal StrongBox<int> Parses { get; }

    internal IMcpToolRegistry Registry => host.Services.GetRequiredService<IMcpToolRegistry>();

    internal Uri BaseAddress => host.BaseAddress;

    internal static async Task<ToolsCallRig> StartAsync(
        ApiLiteMcpHostRegistration registration, Action<IServiceCollection>? services = null,
        McpEras eras = McpEras.Both)
    {
        var parses = new StrongBox<int>();
        var options = new ApiLiteOptions();
        LegacyPinHost.Configure(options);
        options.Mcp.Eras = eras;
        var started = await LoopbackMcpHost.StartAsync(
            collection =>
            {
                services?.Invoke(collection);
                collection.AddApiLite();
            },
            app =>
            {
                app.Use((context, next) =>
                {
                    context.Items[McpJsonRpc.ParseCountItem] = parses;
                    return next(context);
                });
                McpEndpoint.Map(app, registration, options);
            });
        return new ToolsCallRig(started, parses);
    }

    // The tool error the gates answer with (kind forbidden, whatever the text), as the era writes it.
    internal static string Refused(int id, string text, bool modern) =>
        "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":{" + (modern ? "\"resultType\":\"complete\"," : "")
        + "\"isError\":true,\"content\":[{\"type\":\"text\",\"text\":\"" + text + "\"}],"
        + "\"structuredContent\":{\"schemaVersion\":1,\"type\":\"tool_error\",\"kind\":\"forbidden\",\"message\":\""
        + text + "\"}}}";

    internal static string Call(int id, string tool, string arguments = "{}") =>
        $$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}""";

    internal static HttpRequestMessage ModernRequest(string body, string tool, string? user = null)
    {
        var request = Legacy(ModernMeta.Complete(body), user);
        request.Headers.Add("MCP-Protocol-Version", ModernVersion);
        request.Headers.Add("Mcp-Method", "tools/call");
        request.Headers.Add("Mcp-Name", tool);
        return request;
    }

    internal static HttpRequestMessage Legacy(string body, string? user = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (user is not null) request.Headers.Add(SecHeaderAuthenticator.Header, user);
        return request;
    }

    internal Task<WireReply> ModernAsync(int id, string tool, string arguments = "{}", string? user = null) =>
        SendAsync(ModernRequest(Call(id, tool, arguments), tool, user));

    internal Task<WireReply> LegacyAsync(int id, string tool, string arguments = "{}", string? user = null) =>
        SendAsync(Legacy(Call(id, tool, arguments), user));

    internal async Task<WireReply> SendAsync(HttpRequestMessage request)
    {
        Parses.Value = 0;
        using var response = await client.SendAsync(request);
        return await WireReply.ReadAsync(response);
    }

    internal AbortableRequest Start(HttpRequestMessage request) => new AbortableClient(host.BaseAddress).Start(request);

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }
}
