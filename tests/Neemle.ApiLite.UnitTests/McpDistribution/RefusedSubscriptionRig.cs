using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal sealed class RefusedSubscriptionRig : IDisposable
{
    private readonly ServiceProvider services;

    internal RefusedSubscriptionRig()
    {
        services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IMcpChangeSignal>(Signal)
            .AddSingleton<ILogger<McpListenRegistry>>(Log)
            .AddApiLite(options =>
            {
                options.Mcp.Eras = McpEras.Both;
                options.Mcp.TimeProvider = new ManualTimeProvider();
            })
            .BuildServiceProvider();
        services.GetRequiredService<McpBaseCatalogue>().Bind(LegacyPinHost.Registration);
    }

    internal RefusingSignal Signal { get; } = new();

    internal RecordingListenLog Log { get; } = new();

    internal McpListenRegistry Registry => services.GetRequiredService<McpListenRegistry>();

    internal IMcpToolRegistry Tools => services.GetRequiredService<IMcpToolRegistry>();

    internal async Task<string> DiscoverAsync()
    {
        var context = new DefaultHttpContext { RequestServices = services };
        using var response = new MemoryStream();
        context.Response.Body = response;
        using var request = JsonDocument.Parse("""{"jsonrpc":"2.0","id":1,"method":"server/discover"}""");
        var call = new McpModernCall(context, "server/discover", "1", request.RootElement, new McpCaller(null));
        await (await McpServerDiscover.HandleAsync(call)).ExecuteAsync(context);
        return Encoding.UTF8.GetString(response.ToArray());
    }

    internal async Task<(McpListenCall Call, string First)> OpenAsync(string id)
    {
        var added = Registry.NextAdded;
        var sink = new McpListenSink();
        var lifetime = new McpListenLifetime();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Features.Set<IHttpRequestLifetimeFeature>(lifetime);
        context.Response.Body = sink;
        context.Request.Headers.Accept = "text/event-stream";
        var parameters = McpListenRig.ToolsFilter;
        IResult result;
        using (var document = JsonDocument.Parse($"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"params\":{parameters}}}"))
            result = await McpSubscriptionsListen.HandleAsync(new McpModernCall(
                context, McpSubscriptionsListen.Method, id, document.RootElement, new McpCaller(null)));
        var call = new McpListenCall(context, sink, lifetime, result.ExecuteAsync(context));
        var first = await sink.NextAsync();
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        call.Subscription = await added.WaitAsync(McpListenRig.Detector);
        return (call, first);
    }

    public void Dispose() => services.Dispose();
}
