using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal sealed class McpListenRig
{
    internal static readonly TimeSpan Detector = TimeSpan.FromSeconds(10);

    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    internal const string ToolsFilter = """{"notifications":{"toolsListChanged":true}}""";

    private readonly IServiceProvider services;

    internal McpListenRig(Action<McpOptions>? configure = null)
    {
        var options = new ApiLiteOptions();
        options.Mcp.TimeProvider = Time;
        options.Mcp.KeepAlive = Interval;
        configure?.Invoke(options.Mcp);
        Registry = new McpListenRegistry(Stopping.Token);
        Budget = new McpStreamBudget(options.Mcp.MaxStreams);
        services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(options)
            .AddSingleton(Budget)
            .AddSingleton(Registry)
            .AddSingleton<IMcpToolRegistry>(new InMemoryMcpToolRegistry(() => []))
            .AddSingleton<IMcpChangeSignal>(new InMemoryMcpChangeSignal())
            .BuildServiceProvider();
    }

    internal ManualTimeProvider Time { get; } = new();

    internal CancellationTokenSource Stopping { get; } = new();

    internal McpListenRegistry Registry { get; }

    internal McpStreamBudget Budget { get; }

    internal async Task<McpListenCall> StartAsync(
        string? parameters = ToolsFilter, string id = "1", string? user = null,
        Func<CancellationToken, Task>? gate = null)
    {
        var (context, sink, lifetime) = StreamContext(services, gate);
        var tail = parameters is null ? "" : ",\"params\":" + parameters;
        IResult result;
        using (var document = JsonDocument.Parse($"{{\"jsonrpc\":\"2.0\",\"id\":{id}{tail}}}"))
            result = await McpSubscriptionsListen.HandleAsync(new McpModernCall(
                context, McpSubscriptionsListen.Method, id, document.RootElement, new McpCaller(user)));
        return new McpListenCall(context, sink, lifetime, result.ExecuteAsync(context));
    }

    internal static (DefaultHttpContext Context, McpListenSink Sink, McpListenLifetime Lifetime) StreamContext(
        IServiceProvider services, Func<CancellationToken, Task>? gate, string accept = "text/event-stream")
    {
        var sink = new McpListenSink();
        if (gate is not null) sink.Gate = gate;
        var lifetime = new McpListenLifetime();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Features.Set<IHttpRequestLifetimeFeature>(lifetime);
        context.Response.Body = sink;
        context.Request.Headers.Accept = accept;
        return (context, sink, lifetime);
    }

    internal async Task<McpListenCall> OpenAsync(string? parameters = ToolsFilter, string id = "1")
    {
        var added = Registry.NextAdded;
        var call = await StartAsync(parameters, id);
        var first = await call.Sink.NextAsync();
        Assert.Contains("notifications/subscriptions/acknowledged", first, StringComparison.Ordinal);
        call.Subscription = await added.WaitAsync(Detector);
        return call;
    }

    internal static ReadOnlyMemory<byte> Json(int number) =>
        System.Text.Encoding.UTF8.GetBytes("{\"n\":" + number + "}");

    internal static string Frame(string json) => "event: message\ndata: " + json + "\n\n";

    internal static string Acknowledged(string id, string honoured) => Frame(
        "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/subscriptions/acknowledged\",\"params\":{\"_meta\":{"
        + "\"io.modelcontextprotocol/subscriptionId\":" + id + "},\"notifications\":" + honoured + "}}");

    internal static string Completed(string id) => Frame(PollWire.Completed(id));
}
