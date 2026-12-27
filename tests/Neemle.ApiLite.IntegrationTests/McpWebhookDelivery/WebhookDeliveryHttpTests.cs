using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class WebhookDeliveryHttpTests
{
    private const string Subscribe =
        "{\"name\":\"orders\",\"delivery\":{\"mode\":\"webhook\",\"url\":\"https://callback.example/hook\","
        + "\"secret\":\"whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw\"}}";

    private sealed class Endpoint : IMcpWebhookClient
    {
        internal TaskCompletionSource<string> Delivered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<McpWebhookResponse> SendAsync(
            McpWebhookRequest request, CancellationToken cancellationToken = default)
        {
            var body = Encoding.UTF8.GetString(request.Body.Span);
            if (body.Contains("\"eventId\"", StringComparison.Ordinal)) Delivered.TrySetResult(body);
            return Task.FromResult(new McpWebhookResponse(McpWebhookOutcome.Answered, 200, request.Body));
        }
    }

    [Fact(DisplayName = "[UC-045] [APIL-120 AC10] a started host delivers a published occurrence to a subscription "
                        + "made over HTTP")]
    public async Task A_published_occurrence_is_delivered()
    {
        var endpoint = new Endpoint();
        await using var rig = await EventsHttpRig.StartAsync(
            events: true, authenticated: true,
            configure: options =>
            {
                options.EventDelivery = McpEventDelivery.Webhook;
                options.WebhookReadMs = 20;
            },
            services: collection => collection.AddSingleton<IMcpWebhookClient>(endpoint));
        rig.Registry.Add(EventsCoreFixtures.Type("orders", delivery: McpEventDelivery.Webhook));
        using var request = EventsHttpRig.Request("events/subscribe", Subscribe, EventsHttpRig.Version, "orders");
        request.Headers.Add(SecHeaderAuthenticator.Header, EventsHttpRig.Plain);
        using var response = await rig.OpenAsync(request);

        await rig.PublishAsync("evt_1");
        var body = await endpoint.Delivered.Task.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(200, (int)response.StatusCode);
        Assert.StartsWith("{\"eventId\":\"evt_1\",\"name\":\"orders\",", body, StringComparison.Ordinal);
    }
}
