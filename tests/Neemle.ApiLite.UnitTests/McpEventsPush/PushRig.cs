using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal sealed class PushRig : IDisposable
{
    private readonly PollRig rig;

    internal PushRig(
        Action<McpOptions>? configure = null, Action<IServiceCollection>? services = null,
        McpToolSecurity? security = null) => rig = new PollRig(
            options =>
            {
                options.TimeProvider = Clock;
                options.KeepAlive = TimeSpan.FromHours(1);
                options.ProgressWriteTimeout = PushClock.WriteLimit;
                configure?.Invoke(options);
            },
            collection =>
            {
                collection.AddSingleton(new McpListenRegistry(Stopping.Token));
                services?.Invoke(collection);
            },
            security, McpEventDelivery.Poll | McpEventDelivery.Push);

    internal PushClock Clock { get; } = new();

    internal CancellationTokenSource Stopping { get; } = new();

    internal PollRig Poll => rig;

    internal IMcpEventTypeRegistry Registry => rig.Registry;

    internal IMcpEventSource Source => rig.Source;

    internal McpEventStreams Streams => rig.Services.GetRequiredService<McpEventStreams>();

    internal McpStreamBudget Budget => rig.Services.GetRequiredService<McpStreamBudget>();

    internal static string Meta(string id = "1") =>
        "\"_meta\":{\"io.modelcontextprotocol/subscriptionId\":" + id + "}";

    internal static string Notification(string kind, string members) =>
        "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/events/" + kind + "\",\"params\":{" + Meta()
        + "," + members + "}}";

    internal static string Active(string cursor, bool truncated = false, int heartbeat = 30000) =>
        Notification("active", "\"cursor\":\"" + cursor + "\",\"truncated\":" + (truncated ? "true" : "false")
            + ",\"heartbeatMs\":" + heartbeat);

    internal static string Terminated(int code, string message, string? data = null) =>
        Notification("terminated", "\"error\":{\"code\":" + code + ",\"message\":\"" + message + "\""
            + (data is null ? "" : ",\"data\":" + data) + "}");

    internal static McpEventBatch Batch(string cursor, params McpEventOccurrence[] events) =>
        new(events, cursor, false, false);

    internal static McpEventOccurrence Occurrence(string id, string cursor, string data = "{}") =>
        new(id, PollRig.Orders, DateTimeOffset.UnixEpoch, EventSourceRig.Json(data), cursor);

    internal Task<McpEventOccurrence> PublishAsync(string id, string data = "{}", string? arguments = null) =>
        EventSourceRig.Publish(Source, PollRig.Orders, arguments, data, id);

    internal Task<string> HeadAsync() => EventSourceRig.From(Source);

    internal async Task<PushCall> StartAsync(PushAsk ask)
    {
        var sink = new McpListenSink();
        if (ask.Gate is not null) sink.Gate = ask.Gate;
        var lifetime = new McpListenLifetime();
        var context = new DefaultHttpContext { RequestServices = rig.Services };
        context.Features.Set<IHttpRequestLifetimeFeature>(lifetime);
        context.Response.Body = sink;
        context.Request.Headers.Accept = ask.Accept;
        context.Request.Headers["Mcp-Name"] = ask.Names;
        rig.Services.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
        var result = await HandleAsync(ask, context);
        return new PushCall(new McpListenCall(context, sink, lifetime, result.ExecuteAsync(context)));
    }

    internal async Task<PushCall> OpenAsync(PushAsk? ask = null)
    {
        var added = Streams.NextAdded;
        var call = await StartAsync(ask ?? new PushAsk(PollRig.Params()));
        call.Removed = await added.WaitAsync(McpListenRig.Detector);
        return call;
    }

    internal async Task<PushCall> ActiveAsync(PushAsk? ask = null)
    {
        var call = await OpenAsync(ask);
        await call.ParamsAsync("active");
        return call;
    }

    internal async Task TickAsync(int milliseconds = 1000)
    {
        await Clock.ArmedAsync();
        Clock.Advance(milliseconds);
    }

    public void Dispose() => rig.Dispose();

    private async Task<IResult> HandleAsync(PushAsk ask, DefaultHttpContext context)
    {
        var tail = ask.Parameters is null ? "" : ",\"params\":" + ask.Parameters;
        using var request = JsonDocument.Parse(
            $"{{\"jsonrpc\":\"2.0\",\"id\":{ask.Id},\"method\":\"{ask.Method}\"{tail}}}");
        Assert.True(rig.Services.GetRequiredService<McpModernMethodTable>().TryGet(ask.Method, out var handler));
        return await handler(new McpModernCall(
            context, ask.Method, ask.Id, request.RootElement, new McpCaller(ask.User)));
    }
}
