using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.Tests.DeliveryRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DeliveryTests
{
    [Fact(DisplayName = "[SEC][UC-045] [APIL-120 AC1] each occurrence of the subscription's arguments is POSTed once, "
                        + "signed over the bytes sent, with its data unchanged")]
    public async Task Occurrences_are_delivered()
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1", "{\"n\":1.50,\"s\":\"a b\"}");
        await rig.Publish("evt_other", arguments: "{\"a\":1}");
        await rig.Publish("evt_2", "{\"n\":2}");

        await rig.DeliverAsync();
        await rig.DeliverAsync();

        var held = Assert.Single(await rig.HeldAsync());
        Assert.Equal(2, rig.Endpoint.Requests.Count);
        Assert.StartsWith(
            "{\"eventId\":\"evt_1\",\"name\":\"orders\",\"timestamp\":\"2026-01-01T00:00:00+00:00\","
            + "\"data\":{\"n\":1.50,\"s\":\"a b\"},\"cursor\":\"",
            Body(rig.Endpoint.Requests[0]), StringComparison.Ordinal);
        Assert.Contains("\"eventId\":\"evt_2\"", Body(rig.Endpoint.Requests[1]), StringComparison.Ordinal);
        Assert.EndsWith(
            "\"cursor\":\"" + held.Cursor + "\"}", Body(rig.Endpoint.Requests[1]), StringComparison.Ordinal);
        Assert.All(rig.Endpoint.Requests, request =>
        {
            Assert.Equal(new Uri(IntakeRig.Url), request.Url);
            Assert.Equal(4, request.Headers.Count);
            Assert.Equal(0, request.ResponseLimit);
            Assert.Equal(held.Id, Header(request, "X-MCP-Subscription-Id"));
            Assert.Equal(Signature(request), Header(request, "webhook-signature"));
        });
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-120 AC6] two successive messages are judged each in a DI scope of its own")]
    public async Task Each_message_is_judged_in_its_own_scope()
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        await rig.Publish("evt_2");

        await rig.DeliverAsync();

        Assert.Equal(2, rig.Endpoint.Requests.Count);
        Assert.Equal(2, rig.Asked.Count);
        Assert.NotSame(rig.Asked[0].Services, rig.Asked[1].Services);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-120 AC1] [APIL-120 AC6] a subscription with arguments is read and gated "
                        + "with them")]
    public async Task The_arguments_of_a_subscription()
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync(more: "\"arguments\":{\"a\":1}");
        await rig.Publish("evt_without");
        await rig.Publish("evt_mine", arguments: "{\"a\":1}");

        await rig.DeliverAsync();

        var sent = Assert.Single(rig.Endpoint.Requests);
        Assert.Contains("\"eventId\":\"evt_mine\"", Body(sent), StringComparison.Ordinal);
        Assert.Equal("{\"a\":1}", Assert.Single(rig.Asked).Arguments.GetRawText());
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-120 AC1] each subscription gets the occurrences of its own event type "
                        + "only")]
    public async Task Two_event_types()
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        rig.Registry.Add(EventsCoreFixtures.Type("alerts", delivery: McpEventDelivery.Webhook));
        await rig.SubscribeAsync("https://alerts.example/hook", name: "alerts");
        await rig.Publish("evt_order");
        await EventSourceRig.Publish(rig.Source, "alerts", id: "evt_alert");

        await rig.DeliverAsync();

        Assert.Equal(
            ["alerts.example evt_alert", "callback.example evt_order"],
            rig.Endpoint.Requests
                .Select(x => x.Url.Host + " " + JsonElement.Parse(Body(x)).GetProperty("eventId").GetString())
                .Order(StringComparer.Ordinal));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-120 AC1] an expired subscription gets nothing, also when it expires "
                        + "between two messages")]
    public async Task An_expired_subscription_gets_nothing()
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        await rig.Publish("evt_2");
        rig.Endpoint.Answer = _ =>
        {
            rig.Clock.Manual.Advance(TimeSpan.FromHours(2));
            return Status(200);
        };

        await rig.DeliverAsync();
        await rig.DeliverAsync();

        Assert.Single(rig.Endpoint.Requests);
    }

    [Theory(DisplayName = "[UC-045] [APIL-120 AC2] [APIL-120 AC4] a message is retried until a 2xx, with one id and "
                          + "the same bytes, a fresh timestamp and signature, and waits that double")]
    [InlineData(199)]
    [InlineData(302)]
    [InlineData(404)]
    [InlineData(500)]
    public async Task Retried_until_accepted(int status)
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        rig.Endpoint.Answer = _ => Status(rig.Endpoint.Requests.Count < 3 ? status : 204);

        var waits = await rig.DeliverAsync();

        var sent = rig.Endpoint.Requests;
        Assert.Equal(3, sent.Count);
        Assert.Single(sent.Select(request => Header(request, "webhook-id")).Distinct());
        Assert.Single(sent.Select(Body).Distinct());
        Assert.Equal(3, sent.Select(request => Header(request, "webhook-timestamp")).Distinct().Count());
        Assert.Equal(3, sent.Select(request => Header(request, "webhook-signature")).Distinct().Count());
        Assert.All(sent, request => Assert.Equal(Signature(request), Header(request, "webhook-signature")));
        Assert.Equal(2, waits.Count);
        Assert.InRange(waits[0].TotalMilliseconds, 1000, 1999);
        Assert.InRange(waits[1].TotalMilliseconds, 2000, 2999);
        Assert.Equal(0, rig.Delivery.Dropped);
    }

    [Theory(DisplayName = "[UC-045] [APIL-120 AC2] after the last attempt the message is dropped and counted, and the "
                          + "next one is delivered")]
    [InlineData(McpWebhookOutcome.ConnectionRefused)]
    [InlineData(McpWebhookOutcome.Timeout)]
    [InlineData(McpWebhookOutcome.TlsError)]
    public async Task Dropped_after_the_last_attempt(McpWebhookOutcome outcome)
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        await rig.Publish("evt_2");
        rig.Endpoint.Answer = request => Body(request).Contains("evt_1", StringComparison.Ordinal)
            ? new McpWebhookResponse(outcome)
            : Status(200);

        var waits = await rig.DeliverAsync();

        Assert.Equal(6, rig.Endpoint.Requests.Count);
        Assert.Equal(4, waits.Count);
        Assert.Equal(1, rig.Delivery.Dropped);
    }

    [Fact(DisplayName = "[UC-045] [APIL-120 AC2] [APIL-120 AC5] a client that throws is a failed attempt, up to "
                        + "WebhookMaxAttempts")]
    public async Task A_throwing_client()
    {
        using var rig = new DeliveryRig(configure: options => options.WebhookMaxAttempts = 2);
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        rig.Endpoint.Answer = _ => throw new InvalidOperationException("broken client");

        await rig.DeliverAsync();

        Assert.Equal(2, rig.Endpoint.Requests.Count);
        Assert.Equal(1, rig.Delivery.Dropped);
    }

    [Theory(DisplayName = "[UC-045] [APIL-120 AC3] 410 and 413 are not retried; the subscription stays and gets the "
                          + "next occurrence")]
    [InlineData(410)]
    [InlineData(413)]
    public async Task Not_retried(int status)
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        rig.Endpoint.Answer = _ => Status(status);

        var waits = await rig.DeliverAsync();
        await rig.Publish("evt_2");
        await rig.DeliverAsync();

        Assert.Empty(waits);
        Assert.Equal(2, rig.Endpoint.Requests.Count);
        Assert.Single(await rig.HeldAsync());
        Assert.Equal(2, rig.Delivery.Dropped);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-120 AC4] messages and subscriptions have ids of their own, none from the "
                        + "event id")]
    public async Task Ids_are_their_own()
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.SubscribeAsync("https://second.example/hook");
        await rig.Publish("evt_1");
        await rig.Publish("evt_2");

        await rig.DeliverAsync();

        var ids = rig.Endpoint.Requests.Select(request => Header(request, "webhook-id")).ToArray();
        Assert.Equal(4, ids.Distinct().Count());
        Assert.All(ids, id => Assert.DoesNotContain("evt_", id, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-120 AC6] a gate that refuses ends the subscription with one terminated "
                        + "message, asked in a scope of its own")]
    public async Task A_refusal_ends_the_subscription()
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        await rig.Publish("evt_2");
        rig.Endpoint.Answer = _ =>
        {
            rig.Admits = false;
            return Status(200);
        };

        await rig.DeliverAsync();

        Assert.Equal(2, rig.Endpoint.Requests.Count);
        var last = rig.Endpoint.Requests[1];
        Assert.Equal(
            "{\"type\":\"terminated\",\"error\":{\"code\":-32024,\"message\":\"Forbidden\","
            + "\"data\":{\"reason\":\"Access revoked\"}}}",
            Body(last));
        Assert.StartsWith("msg_terminated_", Header(last, "webhook-id"), StringComparison.Ordinal);
        Assert.Equal(Signature(last), Header(last, "webhook-signature"));
        Assert.Empty(await rig.HeldAsync());
        Assert.All(rig.Asked, call =>
        {
            Assert.NotSame(rig.Services, call.Services);
            Assert.Equal(IntakeRig.User, call.Caller.UserId);
            Assert.Equal(JsonValueKind.Object, call.Arguments.ValueKind);
        });
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-120 AC6] an access that no longer admits the caller ends the "
                        + "subscription")]
    public async Task A_lost_access_ends_the_subscription()
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        rig.Registry.Remove("orders");
        rig.Registry.Add(rig.Orders(McpToolAccess.Permission("events.read")));
        await rig.Publish("evt_1");

        await rig.DeliverAsync();

        Assert.Contains("-32024", Body(Assert.Single(rig.Endpoint.Requests)), StringComparison.Ordinal);
        Assert.Empty(await rig.HeldAsync());
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-120 AC6] a removed type, a changed schema or Webhook no longer offered "
                          + "ends the subscription with its code")]
    [InlineData("removed", "{\"code\":-32023,\"message\":\"NotFound\",\"data\":{\"kind\":\"event\"}}")]
    [InlineData("input", "{\"code\":-32026,\"message\":\"Unsupported\","
                         + "\"data\":{\"feature\":\"inputSchema\",\"reason\":\"schema_changed\"}}")]
    [InlineData("payload", "{\"code\":-32026,\"message\":\"Unsupported\","
                           + "\"data\":{\"feature\":\"payloadSchema\",\"reason\":\"schema_changed\"}}")]
    [InlineData("delivery", "{\"code\":-32026,\"message\":\"Unsupported\","
                            + "\"data\":{\"feature\":\"deliveryMode\",\"value\":\"webhook\"}}")]
    public async Task A_changed_type_ends_the_subscription(string change, string error)
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        var type = rig.Orders();
        rig.Registry.Remove("orders");
        if (change == "input") rig.Registry.Add(type with { InputSchema = EventsCoreFixtures.PayloadObject });
        if (change == "payload") rig.Registry.Add(type with { PayloadSchema = "{\"type\":\"object\"}" });
        if (change == "delivery") rig.Registry.Add(rig.Orders(mode: McpEventDelivery.Poll));

        await rig.DeliverAsync();

        Assert.Equal(
            "{\"type\":\"terminated\",\"error\":" + error + "}", Body(Assert.Single(rig.Endpoint.Requests)));
        Assert.Empty(await rig.HeldAsync());
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-120 AC6] a type removed between two messages ends the subscription at "
                        + "the second")]
    public async Task A_type_removed_between_messages()
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        await rig.Publish("evt_2");
        rig.Endpoint.Answer = _ =>
        {
            // Once: the terminated message comes through the same endpoint.
            if (rig.Endpoint.Requests.Count == 1) rig.Registry.Remove("orders");
            return Status(200);
        };

        await rig.DeliverAsync();

        Assert.Equal(2, rig.Endpoint.Requests.Count);
        Assert.Contains("\"code\":-32023", Body(rig.Endpoint.Requests[1]), StringComparison.Ordinal);
        Assert.Empty(await rig.HeldAsync());
    }

    [Fact(DisplayName = "[UC-045] [APIL-120 AC2] the timing options default to 1000, 5 and 1000 and are over zero")]
    public void The_options()
    {
        var options = new McpOptions();

        Assert.Equal(
            (1000, 5, 1000),
            (options.WebhookReadMs, options.WebhookMaxAttempts, options.WebhookRetryBaseMs));
        options.WebhookReadMs = 2;
        options.WebhookMaxAttempts = 3;
        options.WebhookRetryBaseMs = 4;
        Assert.Equal((2, 3, 4), (options.WebhookReadMs, options.WebhookMaxAttempts, options.WebhookRetryBaseMs));
        Assert.Throws<ArgumentOutOfRangeException>(() => options.WebhookReadMs = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.WebhookMaxAttempts = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.WebhookRetryBaseMs = 0);
    }

    // The literal method of the Standard Webhooks scheme, written apart from the signer.
    internal static string Signature(McpWebhookRequest request)
    {
        var key = Convert.FromBase64String(IntakeRig.Secret["whsec_".Length..]);
        var signed = string.Create(
            CultureInfo.InvariantCulture,
            $"{Header(request, "webhook-id")}.{Header(request, "webhook-timestamp")}.{Body(request)}");
        return "v1," + Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(signed)));
    }
}
