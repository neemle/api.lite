using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal sealed class ListChangedRig : IDisposable
{
    internal const string Honoured = """{"toolsListChanged":true}""";

    private readonly ServiceProvider services;

    internal ListChangedRig(Action<McpOptions>? configure = null, bool signalled = true, bool registered = true)
    {
        var collection = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IMcpChangeSignal>(Signal)
            .AddApiLite(options =>
            {
                options.Mcp.TimeProvider = new ManualTimeProvider();
                configure?.Invoke(options.Mcp);
            });
        if (!signalled) collection.RemoveAll<IMcpChangeSignal>();
        if (!registered) collection.RemoveAll<IMcpToolRegistry>();
        services = collection.BuildServiceProvider();
        services.GetRequiredService<McpBaseCatalogue>().Bind(LegacyPinHost.Registration);
    }

    internal SyncChangeSignal Signal { get; } = new();

    internal McpListenRegistry Registry => services.GetRequiredService<McpListenRegistry>();

    internal IMcpToolRegistry Tools => services.GetRequiredService<IMcpToolRegistry>();

    internal void Changed() => Signal.Publish(McpSignalKind.ToolsChanged);

    internal async Task<McpListenCall> StartAsync(
        string parameters = McpListenRig.ToolsFilter, string id = "1", Func<CancellationToken, Task>? gate = null)
    {
        var sink = new McpListenSink();
        if (gate is not null) sink.Gate = gate;
        var lifetime = new McpListenLifetime();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Features.Set<IHttpRequestLifetimeFeature>(lifetime);
        context.Response.Body = sink;
        context.Request.Headers.Accept = "text/event-stream";
        IResult result;
        using (var document = JsonDocument.Parse($"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"params\":{parameters}}}"))
            result = await McpSubscriptionsListen.HandleAsync(new McpModernCall(
                context, McpSubscriptionsListen.Method, id, document.RootElement, new McpCaller(null)));
        return new McpListenCall(context, sink, lifetime, result.ExecuteAsync(context));
    }

    internal async Task<McpListenCall> OpenAsync(string parameters = McpListenRig.ToolsFilter, string id = "1")
    {
        var added = Registry.NextAdded;
        var call = await StartAsync(parameters, id);
        var first = await call.Sink.NextAsync();
        Assert.Contains("notifications/subscriptions/acknowledged", first, StringComparison.Ordinal);
        call.Subscription = await added.WaitAsync(McpListenRig.Detector);
        return call;
    }

    internal static string Notification(string id) => McpListenRig.Frame(
        "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/tools/list_changed\",\"params\":{\"_meta\":{"
        + "\"io.modelcontextprotocol/subscriptionId\":" + id + "}}}");

    internal static async Task NothingElseAsync(McpListenCall call)
    {
        Assert.True(call.Subscription.Send(McpListenRig.Json(99)));
        Assert.Equal(McpListenRig.Frame("{\"n\":99}"), await call.Sink.NextAsync());
    }

    internal static McpRuntimeTool Tool(string name, params McpToolArgumentSpec[] args) => new(
        new McpToolSpec(name, "runtime tool", args), null, new McpToolSecurity(McpToolAccess.Public),
        _ => Task.FromResult("{}"));

    public void Dispose() => services.Dispose();
}
