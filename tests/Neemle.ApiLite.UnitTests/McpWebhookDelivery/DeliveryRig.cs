using System.Text;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Neemle.ApiLite.Tests;

// The host's clock with a note of each wait that is started on it, so a test moves time only when a wait is there.
internal sealed class NotedClock(ManualTimeProvider inner) : TimeProvider
{
    internal Channel<TimeSpan> Waits { get; } = Channel.CreateUnbounded<TimeSpan>();

    internal ManualTimeProvider Manual => inner;

    public override long TimestampFrequency => inner.TimestampFrequency;

    public override long GetTimestamp() => inner.GetTimestamp();

    public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = inner.CreateTimer(callback, state, dueTime, period);
        Waits.Writer.TryWrite(dueTime);
        return timer;
    }
}

internal sealed class DeliveryRig : IDisposable
{
    internal static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly ServiceProvider provider;

    // The one read of the clock's notes that is under way: a second reader would take a note from it.
    private Task<TimeSpan>? next;

    internal DeliveryRig(
        IMcpWebhookStore? store = null, IMcpEventSource? source = null, Action<McpOptions>? configure = null,
        bool events = true, McpEventDelivery delivery = McpEventDelivery.Poll | McpEventDelivery.Webhook,
        IMcpWebhookClient? client = null, ILoggerProvider? logs = null, Action<IServiceCollection>? register = null)
    {
        var collection = new ServiceCollection().AddLogging().AddApiLite(options =>
        {
            options.Mcp.Events = events;
            options.Mcp.EventDelivery = delivery;
            options.Mcp.EventCursorKey = EventSourceRig.Key;
            options.Mcp.TimeProvider = Clock;
            LegacyPinHost.Configure(options);
            configure?.Invoke(options.Mcp);
        });
        collection.AddSingleton(client ?? Endpoint);
        if (logs is not null) collection.AddSingleton(logs);
        if (store is not null) collection.AddSingleton(store);
        if (source is not null) collection.AddSingleton(source);
        register?.Invoke(collection);
        provider = collection.BuildServiceProvider(validateScopes: register is not null);
    }

    internal NotedClock Clock { get; } = new(new ManualTimeProvider());

    internal CallbackDouble Endpoint { get; } = new();

    // What the type's gate answers, and what it was asked with.
    internal bool Admits { get; set; } = true;

    internal List<McpToolInvocation> Asked { get; } = [];

    internal IServiceProvider Services => provider;

    internal McpWebhookDelivery Delivery => provider.GetRequiredService<McpWebhookDelivery>();

    internal IMcpEventTypeRegistry Registry => provider.GetRequiredService<IMcpEventTypeRegistry>();

    internal IMcpEventSource Source => provider.GetRequiredService<IMcpEventSource>();

    internal IMcpWebhookStore Store => provider.GetRequiredService<IMcpWebhookStore>();

    internal McpEventType Orders(McpToolAccess? access = null, McpEventDelivery mode = McpEventDelivery.Webhook) =>
        EventsCoreFixtures.Type(
            "orders",
            new McpToolSecurity(access ?? McpToolAccess.Public, call =>
            {
                lock (Asked) Asked.Add(call);
                return Task.FromResult(Admits);
            }),
            mode);

    // Subscribes to orders through the method and forgets the verification request and the gate's first question.
    internal async Task SubscribeAsync(string url = IntakeRig.Url, string more = "", string name = "orders")
    {
        if (Registry.Snapshot().Types.Count == 0) Registry.Add(Orders());
        using var scope = provider.CreateScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
        var request = PollWire.Request("events/subscribe", IntakeRig.Subscribe(name, url, more: more));
        var reply = await McpDispatch.CallAsync(context, request, IntakeRig.User);
        Xunit.Assert.Contains("\"result\"", reply.Body, StringComparison.Ordinal);
        Endpoint.Requests.Clear();
        Asked.Clear();
    }

    internal Task Publish(string id, string data = "{}", string? arguments = null) =>
        EventSourceRig.Publish(Source, "orders", arguments, data, id);

    internal async Task<IReadOnlyList<McpWebhookSubscription>> HeldAsync() =>
        await Store.ListActiveAsync(Clock.GetUtcNow());

    // The next retry wait a pass starts.
    internal async Task<TimeSpan> RetryWaitAsync()
    {
        next ??= Clock.Waits.Reader.ReadAsync().AsTask();
        var wait = await next.WaitAsync(Bound);
        next = null;
        return wait;
    }

    // One scan and its passes, moving the clock over every retry wait; answers the waits in order.
    internal async Task<List<TimeSpan>> DeliverAsync() =>
        await DrainAsync(Task.WhenAll(await Delivery.ScanAsync(CancellationToken.None)));

    internal async Task<List<TimeSpan>> DrainAsync(Task passes)
    {
        var waits = new List<TimeSpan>();
        while (true)
        {
            next ??= Clock.Waits.Reader.ReadAsync().AsTask();
            if (await Task.WhenAny(passes, next).WaitAsync(Bound) == passes) break;
            var wait = await next;
            next = null;
            waits.Add(wait);
            Clock.Manual.Advance(wait);
        }

        await passes;
        return waits;
    }

    internal static McpWebhookResponse Status(int status) => new(McpWebhookOutcome.Answered, status);

    internal static string Body(McpWebhookRequest request) => Encoding.UTF8.GetString(request.Body.Span);

    internal static string Header(McpWebhookRequest request, string name) =>
        request.Headers.Single(header => header.Key == name).Value;

    public void Dispose() => provider.Dispose();
}
