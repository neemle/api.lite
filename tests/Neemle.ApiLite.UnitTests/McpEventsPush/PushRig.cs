using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal sealed class PushRig : IDisposable
{
    internal const string Orders = "orders";

    private readonly ServiceProvider provider;

    internal PushRig(
        Action<McpOptions>? configure = null, Action<IServiceCollection>? services = null,
        McpToolSecurity? security = null)
    {
        var collection = new ServiceCollection().AddLogging().AddApiLite(options =>
        {
            options.Mcp.Events = true;
            options.Mcp.EventDelivery = McpEventDelivery.Poll | McpEventDelivery.Push;
            options.Mcp.EventCursorKey = EventSourceRig.Key;
            options.Mcp.TimeProvider = Clock;
            options.Mcp.KeepAlive = TimeSpan.FromHours(1);
            options.Mcp.ProgressWriteTimeout = PushClock.WriteLimit;
            LegacyPinHost.Configure(options);
            configure?.Invoke(options.Mcp);
        });
        collection.AddSingleton(new McpListenRegistry(Stopping.Token));
        services?.Invoke(collection);
        provider = collection.BuildServiceProvider();
        Registry.Add(Type(security));
    }

    internal PushClock Clock { get; } = new();

    internal CancellationTokenSource Stopping { get; } = new();

    internal IMcpEventTypeRegistry Registry => provider.GetRequiredService<IMcpEventTypeRegistry>();

    internal IMcpEventSource Source => provider.GetRequiredService<IMcpEventSource>();

    internal McpEventStreams Streams => provider.GetRequiredService<McpEventStreams>();

    internal McpStreamBudget Budget => provider.GetRequiredService<McpStreamBudget>();

    internal static McpEventType Type(
        McpToolSecurity? security = null, McpEventDelivery delivery = McpEventDelivery.Push) =>
        EventsCoreFixtures.Type(Orders, security, delivery);

    internal static string Params(string? cursor = null, string more = "", string name = Orders) =>
        "{\"name\":\"" + name + "\",\"cursor\":" + JsonSerializer.Serialize(cursor)
        + (more.Length == 0 ? "" : "," + more) + "}";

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

    internal static string Completed(string id = "1") =>
        "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":{\"resultType\":\"complete\"," + Meta(id) + "}}";

    internal async Task<McpEventOccurrence> PublishAsync(string id, string data = "{}", string? arguments = null) =>
        await EventSourceRig.Publish(Source, Orders, arguments, data, id);

    internal Task<string> HeadAsync() => EventSourceRig.From(Source, Orders);

    internal async Task<PushCall> StartAsync(PushAsk ask)
    {
        var sink = new McpListenSink();
        if (ask.Gate is not null) sink.Gate = ask.Gate;
        var lifetime = new McpListenLifetime();
        var response = new PushResponse();
        var context = new DefaultHttpContext { RequestServices = provider };
        context.Features.Set<IHttpRequestLifetimeFeature>(lifetime);
        context.Features.Set<IHttpResponseFeature>(response);
        context.Response.Body = sink;
        context.Request.Headers.Accept = ask.Accept;
        context.Request.Headers["Mcp-Name"] = ask.Names;
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
        var result = await HandleAsync(ask, context);
        return new PushCall(context, sink, lifetime, result.ExecuteAsync(context)) { Response = response };
    }

    internal async Task<PushCall> OpenAsync(PushAsk? ask = null)
    {
        var added = Streams.NextAdded;
        var call = await StartAsync(ask ?? new PushAsk(Params()));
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

    public void Dispose() => provider.Dispose();

    private async Task<IResult> HandleAsync(PushAsk ask, DefaultHttpContext context)
    {
        var tail = ask.Parameters is null ? "" : ",\"params\":" + ask.Parameters;
        using var request = JsonDocument.Parse(
            $"{{\"jsonrpc\":\"2.0\",\"id\":{ask.Id},\"method\":\"{ask.Method}\"{tail}}}");
        Assert.True(provider.GetRequiredService<McpModernMethodTable>().TryGet(ask.Method, out var handler));
        return await handler(new McpModernCall(
            context, ask.Method, ask.Id, request.RootElement, new McpCaller(ask.User)));
    }
}
