using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class WebhookOwnershipHttpTests
{
    private const string Subscribe =
        "{\"name\":\"orders\",\"delivery\":{\"mode\":\"webhook\",\"url\":\"https://callback.example/hook\","
        + "\"secret\":\"whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw\"}}";

    private const string Unsubscribe =
        "{\"name\":\"orders\",\"delivery\":{\"url\":\"https://callback.example/hook\"}}";

    private sealed class Endpoint : IMcpWebhookClient
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource Aborted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<McpWebhookResponse> SendAsync(
            McpWebhookRequest request, CancellationToken cancellationToken = default)
        {
            var body = Encoding.UTF8.GetString(request.Body.Span);
            if (!body.Contains("\"eventId\"", StringComparison.Ordinal))
                return new(McpWebhookOutcome.Answered, 200, request.Body);
            Started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Aborted.TrySetResult();
                throw;
            }

            return new(McpWebhookOutcome.Timeout);
        }
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-177 AC3] over HTTP an unsubscribe aborts the delivery in flight")]
    public async Task An_unsubscribe_aborts_the_delivery()
    {
        var bound = TimeSpan.FromSeconds(30);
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
        await PostAsync(rig, "events/subscribe", Subscribe);
        await rig.PublishAsync("evt_1");
        await endpoint.Started.Task.WaitAsync(bound);

        var status = await PostAsync(rig, "events/unsubscribe", Unsubscribe);
        await endpoint.Aborted.Task.WaitAsync(bound);

        Assert.Equal(200, status);
    }

    private static async Task<int> PostAsync(EventsHttpRig rig, string method, string parameters)
    {
        using var request = EventsHttpRig.Request(method, parameters, EventsHttpRig.Version, "orders");
        request.Headers.Add(SecHeaderAuthenticator.Header, EventsHttpRig.Plain);
        using var response = await rig.OpenAsync(request);
        return (int)response.StatusCode;
    }
}
