using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

// The endpoint of the subscriptions: it echoes what it is sent unless the test says otherwise.
internal sealed class CallbackDouble : IMcpWebhookClient
{
    internal List<McpWebhookRequest> Requests { get; } = [];

    internal Func<McpWebhookRequest, McpWebhookResponse> Answer { get; set; } =
        request => new(McpWebhookOutcome.Answered, 200, request.Body);

    public Task<McpWebhookResponse> SendAsync(McpWebhookRequest request, CancellationToken cancellationToken = default)
    {
        lock (Requests) Requests.Add(request);
        return Task.FromResult(Answer(request));
    }
}

internal sealed class IntakeRig : IDisposable
{
    internal const string User = EventsCoreFixtures.User;
    internal const string Secret = "whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw";
    internal const string Url = "https://callback.example/hook";

    private readonly ServiceProvider provider;

    internal IntakeRig(IMcpWebhookStore? store = null, IMcpEventSource? source = null)
    {
        var collection = new ServiceCollection().AddLogging().AddApiLite(options =>
        {
            options.Mcp.Events = true;
            options.Mcp.EventDelivery = McpEventDelivery.Poll | McpEventDelivery.Webhook;
            options.Mcp.EventCursorKey = EventSourceRig.Key;
            options.Mcp.TimeProvider = Clock;
            LegacyPinHost.Configure(options);
        });
        collection.AddSingleton<IMcpWebhookClient>(Endpoint);
        if (store is not null) collection.AddSingleton(store);
        if (source is not null) collection.AddSingleton(source);
        provider = collection.BuildServiceProvider();
        Registry.Add(EventsCoreFixtures.Type("orders", delivery: McpEventDelivery.Webhook));
        Registry.Add(EventsCoreFixtures.Type("polled"));
        Registry.Add(EventsCoreFixtures.Type(
            "closed", new McpToolSecurity(McpToolAccess.Public, _ => Task.FromResult(false)),
            McpEventDelivery.Webhook));
    }

    internal ManualTimeProvider Clock { get; } = new();

    internal CallbackDouble Endpoint { get; } = new();

    internal IServiceProvider Services => provider;

    internal IMcpEventTypeRegistry Registry => provider.GetRequiredService<IMcpEventTypeRegistry>();

    internal IMcpEventSource Source => provider.GetRequiredService<IMcpEventSource>();

    internal IMcpWebhookStore Store => provider.GetRequiredService<IMcpWebhookStore>();

    internal static string Subscribe(
        string name = "orders", string url = Url, string secret = Secret, string more = "") =>
        "{\"name\":\"" + name + "\",\"delivery\":{\"mode\":\"webhook\",\"url\":\"" + url + "\",\"secret\":\""
        + secret + "\"}" + (more.Length == 0 ? "" : "," + more) + "}";

    internal static string Unsubscribe(string name = "orders", string url = Url, string more = "") =>
        "{\"name\":\"" + name + "\",\"delivery\":{\"url\":\"" + url + "\"}"
        + (more.Length == 0 ? "" : "," + more) + "}";

    internal Task<(int Status, string Body)> SubscribeAsync(string? parameters = null, string? user = User) =>
        CallAsync("events/subscribe", parameters ?? Subscribe(), user);

    internal Task<(int Status, string Body)> UnsubscribeAsync(string? parameters = null, string? user = User) =>
        CallAsync("events/unsubscribe", parameters ?? Unsubscribe(), user);

    internal async Task<IReadOnlyList<McpWebhookSubscription>> HeldAsync() =>
        await Store.ListActiveAsync(Clock.GetUtcNow());

    public void Dispose() => provider.Dispose();

    private Task<(int Status, string Body)> CallAsync(string method, string? parameters, string? user)
    {
        var context = new DefaultHttpContext { RequestServices = provider };
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
        return McpDispatch.CallAsync(context, PollWire.Request(method, parameters), user);
    }
}
