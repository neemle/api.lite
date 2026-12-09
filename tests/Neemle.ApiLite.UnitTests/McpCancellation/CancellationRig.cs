using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

// The real pipeline on the Kestrel loopback host of APIL-172: POST /mcp reaches McpEndpoint, the host and the runtime
// registry exactly as an application's request does.
internal sealed class CancellationRig : IAsyncDisposable
{
    internal static readonly TimeSpan Detector = TimeSpan.FromSeconds(10);

    private readonly LoopbackMcpHost host;

    private CancellationRig(LoopbackMcpHost host) => this.host = host;

    internal IMcpToolRegistry Registry => host.Services.GetRequiredService<IMcpToolRegistry>();

    internal static async Task<CancellationRig> StartAsync(McpHost mcpHost)
    {
        var options = new ApiLiteOptions();
        var started = await LoopbackMcpHost.StartAsync(
            services => services.AddApiLite(),
            app => McpEndpoint.Map(app, new("apil89.cancellation", nameof(CancellationRig), _ => mcpHost), options));
        return new CancellationRig(started);
    }

    // The request is started on a connection the test can cut (AbortableClient), not completed.
    internal AbortableRequest Start(string tool) => new AbortableClient(host.BaseAddress).Start(
        new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                $$$"""{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{} }}""",
                Encoding.UTF8, "application/json"),
        });

    internal static McpRuntimeTool Tool(string name, Func<McpToolInvocation, Task<string>> handler, McpToolSecurity? security = null) =>
        new(new McpToolSpec(name, "runtime " + name, []), null, security ?? new McpToolSecurity(McpToolAccess.Public), handler);

    public ValueTask DisposeAsync() => host.DisposeAsync();
}
