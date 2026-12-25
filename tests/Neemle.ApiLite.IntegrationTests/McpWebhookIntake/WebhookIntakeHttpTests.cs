using Microsoft.Extensions.DependencyInjection;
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

    private readonly Endpoint endpoint = new();
    private EventsHttpRig rig = null!;

    private sealed class Endpoint : IMcpWebhookClient
    {
        internal bool Echoes { get; set; } = true;

        public Task<McpWebhookResponse> SendAsync(
            McpWebhookRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new McpWebhookResponse(McpWebhookOutcome.Answered, Echoes ? 200 : 500, request.Body));
    }

    public async Task InitializeAsync()
    {
        rig = await EventsHttpRig.StartAsync(
            events: true, authenticated: true,
            configure: options => options.EventDelivery = McpEventDelivery.Webhook,
            services: collection => collection.AddSingleton<IMcpWebhookClient>(endpoint));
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

        Assert.Contains("\"code\":-32027,", made.Body, StringComparison.Ordinal);
        Assert.Contains("\"code\":-32023,", removed.Body, StringComparison.Ordinal);
    }

    private async Task<(int Status, string Body)> PostAsync(string method, string parameters)
    {
        using var request = EventsHttpRig.Request(method, parameters, EventsHttpRig.Version, "orders");
        request.Headers.Add(SecHeaderAuthenticator.Header, EventsHttpRig.Plain);
        using var response = await rig.OpenAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}
