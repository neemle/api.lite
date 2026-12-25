using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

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

    internal static string Revoked { get; } =
        Terminated(-32024, "Forbidden", "{\"reason\":\"Access revoked\"}");

    internal PushClock Clock { get; } = new();

    internal CancellationTokenSource Stopping { get; } = new();

    internal PollRig Poll => rig;

    internal IMcpEventTypeRegistry Registry => rig.Registry;

    internal IMcpEventSource Source => rig.Source;

    internal McpEventStreams Streams => rig.Services.GetRequiredService<McpEventStreams>();

    internal McpStreamBudget Budget => rig.Services.GetRequiredService<McpStreamBudget>();

    internal static string Notification(string kind, string members) =>
        "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/events/" + kind + "\",\"params\":{" + PollWire.Meta("1")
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

    internal static Func<CancellationToken, Task> FailsWhen(Func<int, bool> failing, StrongBox<int>? writes = null)
    {
        var count = writes ?? new StrongBox<int>();
        return _ => failing(++count.Value) ? throw new IOException("gone") : Task.CompletedTask;
    }

    internal Task<McpEventOccurrence> PublishAsync(string id, string data = "{}", string? arguments = null) =>
        rig.Publish(id, data, arguments);

    internal Task<string> HeadAsync() => EventSourceRig.From(Source);

    internal async Task<PushCall> StartAsync(PushAsk ask)
    {
        var (context, sink, lifetime) = McpListenRig.StreamContext(rig.Services, ask.Gate, ask.Accept);
        rig.Services.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
        if (ask.Flush is not null) sink.FlushGate = ask.Flush;
        var request = PollWire.Request(ask.Method, ask.Parameters, ask.Id);
        var result = await McpDispatch.HandleAsync(context, request, ask.User);
        return new PushCall(new McpListenCall(context, sink, lifetime, result.ExecuteAsync(context)));
    }

    internal async Task<PushCall> OpenAsync(PushAsk? ask = null)
    {
        var added = Streams.NextAdded;
        var call = await StartAsync(ask ?? new PushAsk(PollWire.Params()));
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
}
