using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class WebhookIntakeHttpTests : IAsyncLifetime
{
    private const string Subscribe =
        "{\"name\":\"orders\",\"delivery\":{\"mode\":\"webhook\",\"url\":\"https://callback.example/hook\","
        + "\"secret\":\"whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw\"}}";

    private const string Unsubscribe =
        "{\"name\":\"orders\",\"delivery\":{\"url\":\"https://callback.example/hook\"}}";

    private const string Key = "MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw";

    // A secret that is too short, so that it is refused.
    private const string Sentinel = "c2VudGluZWw=";

    private const string Delivery =
        "\"delivery\":{\"mode\":\"webhook\",\"url\":\"https://callback.example/hook\","
        + "\"secret\":\"whsec_" + Key + "\"}";

    private readonly Endpoint endpoint = new();
    private readonly Capture logs = new();
    private EventsHttpRig rig = null!;

    private sealed class Endpoint : IMcpWebhookClient
    {
        internal bool Echoes { get; set; } = true;

        internal int Asked { get; private set; }

        public Task<McpWebhookResponse> SendAsync(
            McpWebhookRequest request, CancellationToken cancellationToken = default)
        {
            Asked++;
            return Task.FromResult(
                new McpWebhookResponse(McpWebhookOutcome.Answered, Echoes ? 200 : 500, request.Body));
        }
    }

    private sealed class Capture : ILoggerProvider, ILogger
    {
        internal ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            Lines.Enqueue(state.ToString() ?? "");
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue(formatter(state, exception) + " " + exception);

        public void Dispose()
        {
        }
    }

    public async Task InitializeAsync()
    {
        rig = await EventsHttpRig.StartAsync(
            events: true, authenticated: true,
            configure: options => options.EventDelivery = McpEventDelivery.Webhook,
            services: collection => collection
                .AddSingleton<IMcpWebhookClient>(endpoint)
                .AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(logs)));
        rig.Registry.Add(EventsCoreFixtures.Type("orders", delivery: McpEventDelivery.Webhook));
    }

    public Task DisposeAsync() => rig.DisposeAsync().AsTask();

    [Fact(DisplayName = "[UC-045] [APIL-118 AC1] [APIL-118 AC6] over HTTP a subscription is made and removed")]
    public async Task Subscribe_and_unsubscribe()
    {
        var made = await PostAsync("events/subscribe", Subscribe);
        var removed = await PostAsync("events/unsubscribe", Unsubscribe);

        Assert.Equal((200, 200), (made.Status, removed.Status));
        Assert.Contains("\"id\":\"sub_", made.Body, StringComparison.Ordinal);
        GoldenJson.AssertByteExact(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"resultType\":\"complete\"}}", removed.Body);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-118 AC3] over HTTP an endpoint that does not verify leaves nothing")]
    public async Task An_unverified_endpoint()
    {
        endpoint.Echoes = false;

        var made = await PostAsync("events/subscribe", Subscribe);
        var removed = await PostAsync("events/unsubscribe", Unsubscribe);

        Assert.Equal((200, 200), (made.Status, removed.Status));
        Assert.Contains("\"code\":-32027,", made.Body, StringComparison.Ordinal);
        Assert.Contains("\"code\":-32023,", removed.Body, StringComparison.Ordinal);
        Assert.Empty(await HeldAsync());
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-118 AC2] over HTTP a refused request has its status and code and leaves "
                          + "the store as it was")]
    [InlineData("events/subscribe", "{\"name\":\"orders\",\"delivery\":{\"mode\":\"webhook\","
        + "\"url\":\"http://callback.example/hook\",\"secret\":\"whsec_" + Key + "\"}}", "orders", 400, -32602)]
    [InlineData("events/subscribe", "{\"name\":\"orders\",\"delivery\":{\"mode\":\"webhook\","
        + "\"url\":\"https://callback.example/hook\",\"secret\":\"whsec_" + Sentinel + "\"}}", "orders", 400, -32602)]
    [InlineData("events/subscribe", "{\"name\":\"nothing\"," + Delivery + "}", "nothing", 200, -32023)]
    [InlineData("events/unsubscribe", "{\"name\":\"orders\",\"delivery\":{\"url\":\"https://callback.example/other\"}}",
        "orders", 200, -32023)]
    [InlineData("events/unsubscribe", "{\"name\":\"orders\"}", "orders", 400, -32602)]
    [InlineData("events/unsubscribe", "{\"name\":\"orders\",\"delivery\":{\"url\":\"https://callback.example/hook\","
        + "\"url\":\"https://callback.example/hook\"}}", "orders", 400, -32602)]
    public async Task A_refused_request(string method, string parameters, string name, int status, int code)
    {
        await PostAsync("events/subscribe", Subscribe);
        var before = Assert.Single(await HeldAsync());

        var reply = await PostAsync(method, parameters, name);

        Assert.Equal(status, reply.Status);
        Assert.Contains("\"code\":" + code + ",", reply.Body, StringComparison.Ordinal);
        Assert.Same(before, Assert.Single(await HeldAsync()));
        // Asked once, by the subscription made above.
        Assert.Equal(1, endpoint.Asked);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-118 AC2] in the legacy era neither method is found, and nothing is "
                          + "stored or sent")]
    [InlineData("events/subscribe", Subscribe)]
    [InlineData("events/unsubscribe", Unsubscribe)]
    public async Task The_legacy_era(string method, string parameters)
    {
        using var request = EventsHttpRig.Request(method, parameters, null, null);
        request.Headers.Add(SecHeaderAuthenticator.Header, EventsHttpRig.Plain);

        using var response = await rig.OpenAsync(request);

        Assert.Equal(200, (int)response.StatusCode);
        Assert.Contains("\"code\":-32601", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(await HeldAsync());
        Assert.Equal(0, endpoint.Asked);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-118 AC8] no log line, answer or exception text holds the secret")]
    public async Task The_secret_stays_out()
    {
        var made = await PostAsync("events/subscribe", Subscribe);
        var held = Assert.Single(await HeldAsync());
        endpoint.Echoes = false;
        var unverified = await PostAsync(
            "events/subscribe", Subscribe.Replace("/hook", "/other", StringComparison.Ordinal));
        var refused = await PostAsync("events/subscribe", Subscribe.Replace(Key, Sentinel, StringComparison.Ordinal));
        var thrown = Assert.Throws<ArgumentException>(() => new McpWebhookSigner("whsec_" + Sentinel));

        Assert.Equal((200, 200, 400), (made.Status, unverified.Status, refused.Status));
        Assert.NotEmpty(logs.Lines);
        string[] texts = [made.Body, unverified.Body, refused.Body, $"{held}", thrown.Message, .. logs.Lines];
        Assert.DoesNotContain(
            texts,
            text => text.Contains(Key, StringComparison.Ordinal) || text.Contains(Sentinel, StringComparison.Ordinal));
    }

    private async Task<IReadOnlyList<McpWebhookSubscription>> HeldAsync() =>
        await rig.Services.GetRequiredService<IMcpWebhookStore>().ListActiveAsync(TimeProvider.System.GetUtcNow());

    private async Task<(int Status, string Body)> PostAsync(string method, string parameters, string name = "orders")
    {
        using var request = EventsHttpRig.Request(method, parameters, EventsHttpRig.Version, name);
        request.Headers.Add(SecHeaderAuthenticator.Header, EventsHttpRig.Plain);
        using var response = await rig.OpenAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}
