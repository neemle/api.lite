using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SubscribeTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private sealed class DurableStore : IMcpWebhookStore
    {
        private readonly InMemoryMcpWebhookStore inner = new();

        public bool IsDurable => true;

        public ValueTask<McpWebhookSubscription?> FindAsync(string id, CancellationToken cancellationToken = default) =>
            inner.FindAsync(id, cancellationToken);

        public ValueTask SaveAsync(
            McpWebhookSubscription subscription, CancellationToken cancellationToken = default) =>
            inner.SaveAsync(subscription, cancellationToken);

        public ValueTask RemoveAsync(string id, CancellationToken cancellationToken = default) =>
            inner.RemoveAsync(id, cancellationToken);

        public ValueTask<IReadOnlyList<McpWebhookSubscription>> ListActiveAsync(
            DateTimeOffset now, CancellationToken cancellationToken = default) =>
            inner.ListActiveAsync(now, cancellationToken);

        public ValueTask<bool> SaveCursorAsync(
            string id, string expected, string cursor, CancellationToken cancellationToken = default) =>
            inner.SaveCursorAsync(id, expected, cursor, cancellationToken);

        public ValueTask<bool> RemoveRevisionAsync(
            string id, string revision, CancellationToken cancellationToken = default) =>
            inner.RemoveRevisionAsync(id, revision, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryClaimAsync(string id, CancellationToken cancellationToken = default) =>
            inner.TryClaimAsync(id, cancellationToken);
    }

    // A source that answers occurrences also to a read from now.
    private sealed class EagerSource : IMcpEventSource
    {
        public ValueTask<McpEventOccurrence> PublishAsync(
            McpEventPublication publication, CancellationToken cancellationToken = default) => default;

        public ValueTask<McpEventBatch> ReadAsync(McpEventRead read, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new McpEventBatch(
                [new McpEventOccurrence("evt_1", read.Name, Start, EventSourceRig.Json("{}"), "c1")],
                "next", true, false));
    }

    [Fact(DisplayName = "[UC-045] [APIL-118 AC1] a subscription answers the golden result and is stored once verified")]
    public async Task The_golden_result()
    {
        using var rig = new IntakeRig();

        var reply = await rig.SubscribeAsync(IntakeRig.Subscribe(more: "\"maxAgeMs\":5000"));

        var id = McpWebhookKey.Id(IntakeRig.User, IntakeRig.Url, "orders", "{}");
        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"resultType\":\"complete\",\"id\":\"" + id
            + "\",\"refreshBefore\":\"2026-01-01T01:00:00+00:00\",\"cursor\":\"" + Cursor(reply.Body)
            + "\",\"truncated\":false}}",
            reply.Body);
        var held = Assert.Single(await rig.HeldAsync());
        Assert.StartsWith("sub_", held.Id, StringComparison.Ordinal);
        Assert.Equal((id, "orders", "{}", IntakeRig.Secret), (held.Id, held.Name, held.Arguments, held.Secret));
        Assert.Equal((new Uri(IntakeRig.Url), IntakeRig.User), (held.Url, held.Caller.UserId));
        Assert.Equal((Cursor(reply.Body), (int?)5000), (held.Cursor, held.MaxAgeMs));
        Assert.Equal(Start.AddHours(1), held.RefreshBefore);
        var sent = Assert.Single(rig.Endpoint.Requests);
        Assert.Contains(sent.Headers, header => header.Key == "X-MCP-Subscription-Id" && header.Value == id);
        Assert.DoesNotContain(IntakeRig.Secret, reply.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(IntakeRig.Secret, held.ToString(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-118 AC1] the id is the key: principal, URL, name and canonical arguments")]
    public void The_id_is_the_key()
    {
        var id = McpWebhookKey.Id("p", "u", "n", "{}");

        Assert.Equal(id, McpWebhookKey.Id("p", "u", "n", "{}"));
        Assert.Equal(
            6,
            new[]
            {
                id, McpWebhookKey.Id("q", "u", "n", "{}"), McpWebhookKey.Id("p", "v", "n", "{}"),
                McpWebhookKey.Id("p", "u", "m", "{}"), McpWebhookKey.Id("p", "u", "n", "{\"a\":1}"),
                McpWebhookKey.Id("pu", "", "n", "{}"),
            }.Distinct().Count());
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-118 AC2] params that cannot be taken answer 400 -32602 before any "
                          + "request or write")]
    [InlineData("null")]
    [InlineData("{\"delivery\":{}}")]
    [InlineData("{\"name\":7}")]
    [InlineData("{\"name\":\"orders\"}")]
    [InlineData("{\"name\":\"orders\",\"delivery\":[]}")]
    [InlineData("{\"name\":\"orders\",\"delivery\":{\"url\":\"https://a.example/\"}}")]
    [InlineData("{\"name\":\"orders\",\"delivery\":{\"mode\":\"poll\"}}")]
    [InlineData("{\"name\":\"orders\",\"delivery\":{\"mode\":\"webhook\",\"url\":7}}")]
    [InlineData("{\"name\":\"orders\",\"delivery\":{\"mode\":\"webhook\",\"url\":\"https://a.example/\"}}")]
    [InlineData("{\"name\":\"orders\",\"delivery\":{\"mode\":\"webhook\",\"url\":\"https://a.example/\","
                + "\"url\":\"https://b.example/\"}}")]
    [InlineData("{\"name\":\"orders\",\"delivery\":{},\"delivery\":{}}")]
    [InlineData("{\"name\":\"orders\",\"ttlMs\":1,\"ttlMs\":2}")]
    public Task A_bad_shape(string parameters) => RefusedAsync(parameters);

    [Theory(DisplayName = "[SEC][UC-045] [APIL-118 AC2] [APIL-118 AC5] a member of the wrong kind, a ttlMs of 0 or "
                          + "less and what the source refuses answer 400 -32602")]
    [InlineData("\"ttlMs\":0")]
    [InlineData("\"ttlMs\":-1")]
    [InlineData("\"ttlMs\":1.5")]
    [InlineData("\"ttlMs\":\"60000\"")]
    [InlineData("\"arguments\":[]")]
    [InlineData("\"arguments\":{\"a\":1,\"a\":2}")]
    [InlineData("\"cursor\":7")]
    [InlineData("\"cursor\":\"AAAA\"")]
    [InlineData("\"maxAgeMs\":\"1\"")]
    [InlineData("\"maxAgeMs\":0")]
    public Task A_bad_member(string member) => RefusedAsync(IntakeRig.Subscribe(more: member));

    [Theory(DisplayName = "[SEC][UC-045] [APIL-118 AC2] a URL that is not absolute https answers 400 -32602")]
    [InlineData("http://callback.example/hook")]
    [InlineData("/hook")]
    [InlineData("not a url")]
    public Task A_url_that_is_not_https(string url) => RefusedAsync(IntakeRig.Subscribe(url: url));

    [Theory(DisplayName = "[SEC][UC-045] [APIL-118 AC2] a secret that is not whsec_ and 24..64 bytes is refused and "
                          + "not echoed")]
    [InlineData(23)]
    [InlineData(65)]
    public async Task A_secret_of_the_wrong_length(int bytes)
    {
        var secret = "whsec_" + Convert.ToBase64String(new byte[bytes]);

        var body = await RefusedAsync(IntakeRig.Subscribe(secret: secret));

        Assert.DoesNotContain(secret, body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[UC-045] [APIL-118 AC2] a secret of 24 and of 64 bytes is accepted")]
    [InlineData(24)]
    [InlineData(64)]
    public async Task A_secret_at_the_bounds(int bytes)
    {
        using var rig = new IntakeRig();

        var reply = await rig.SubscribeAsync(
            IntakeRig.Subscribe(secret: "whsec_" + Convert.ToBase64String(new byte[bytes])));

        Assert.Equal(200, reply.Status);
        Assert.Single(await rig.HeldAsync());
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-118 AC2] an anonymous caller, an unknown name, a refusing gate and a "
                          + "type without Webhook have their codes, before any request or write")]
    [InlineData("orders", null, -32024)]
    [InlineData("nothing", IntakeRig.User, -32023)]
    [InlineData("closed", IntakeRig.User, -32024)]
    [InlineData("polled", IntakeRig.User, -32026)]
    public async Task The_refusals_of_the_type(string name, string? user, int code)
    {
        using var rig = new IntakeRig();

        var reply = await rig.SubscribeAsync(IntakeRig.Subscribe(name), user);

        Assert.Equal(200, reply.Status);
        Assert.Contains("\"code\":" + code + ",", reply.Body, StringComparison.Ordinal);
        Assert.Empty(rig.Endpoint.Requests);
        Assert.Empty(await rig.HeldAsync());
    }

    [Fact(DisplayName = "[UC-045] [APIL-118 AC2] a type without Webhook says which delivery mode it lacks")]
    public async Task A_type_without_webhook_says_what_it_lacks()
    {
        using var rig = new IntakeRig();

        var reply = await rig.SubscribeAsync(IntakeRig.Subscribe("polled"), IntakeRig.User);

        Assert.Contains(
            "\"data\":{\"feature\":\"deliveryMode\",\"value\":\"webhook\"}", reply.Body,
            StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-118 AC2] [APIL-118 AC6] a blank or all-zero user id is not a signed-in "
                          + "caller of either method")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task A_caller_with_no_id(string user)
    {
        using var rig = new IntakeRig();
        await rig.SubscribeAsync();

        var made = await rig.SubscribeAsync(IntakeRig.Subscribe(url: "https://other.example/hook"), user);
        var removed = await rig.UnsubscribeAsync(user: user);

        Assert.Contains("\"code\":-32024,", made.Body, StringComparison.Ordinal);
        Assert.Contains("\"code\":-32024,", removed.Body, StringComparison.Ordinal);
        Assert.Single(rig.Endpoint.Requests);
        Assert.Single(await rig.HeldAsync());
    }

    [Fact(DisplayName = "[UC-045] [APIL-118 AC1] a subject that is not a GUID is a caller of a public type")]
    public async Task A_subject_that_is_not_a_guid()
    {
        using var rig = new IntakeRig();

        await rig.SubscribeAsync(user: "alice");

        Assert.Equal("alice", Assert.Single(await rig.HeldAsync()).Caller.UserId);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-118 AC3] an endpoint that is not verified answers -32027 with the "
                          + "reason and nothing is stored")]
    [InlineData(McpWebhookOutcome.Answered, "challenge_failed")]
    [InlineData(McpWebhookOutcome.ConnectionRefused, "connection_refused")]
    [InlineData(McpWebhookOutcome.Timeout, "timeout")]
    [InlineData(McpWebhookOutcome.TlsError, "tls_error")]
    public async Task An_unverified_endpoint(McpWebhookOutcome outcome, string reason)
    {
        using var rig = new IntakeRig();
        rig.Endpoint.Answer = _ => new(outcome, 500);

        var reply = await rig.SubscribeAsync();

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-32027,\"message\":\"CallbackEndpointError\","
            + "\"data\":{\"reason\":\"" + reason + "\"}}}",
            reply.Body);
        Assert.Empty(await rig.HeldAsync());
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-118 AC4] a refresh keeps the one subscription, resets its end, replaces "
                        + "its secret and makes no verification request")]
    public async Task A_refresh()
    {
        using var rig = new IntakeRig();
        var first = await rig.SubscribeAsync();
        rig.Clock.Advance(TimeSpan.FromMinutes(10));
        var secret = "whsec_" + Convert.ToBase64String(new byte[32]);

        var again = await rig.SubscribeAsync(IntakeRig.Subscribe(secret: secret));

        Assert.Equal(Id(first.Body), Id(again.Body));
        Assert.Single(rig.Endpoint.Requests);
        var held = Assert.Single(await rig.HeldAsync());
        Assert.Equal((secret, (DateTimeOffset?)Start.AddMinutes(70)), (held.Secret, held.RefreshBefore));
    }

    [Fact(DisplayName = "[UC-045] [APIL-118 AC4] the position is the cursor given while occurrences follow it, and "
                        + "from now without one")]
    public async Task The_position()
    {
        using var rig = new IntakeRig();
        var from = Cursor((await rig.SubscribeAsync()).Body);
        await EventSourceRig.Publish(rig.Source, "orders", id: "evt_1");
        var given = IntakeRig.Subscribe(more: "\"cursor\":\"" + from + "\"");

        var kept = Cursor((await rig.SubscribeAsync(given)).Body);
        var now = Cursor((await rig.SubscribeAsync()).Body);
        var head = Cursor((await rig.SubscribeAsync(IntakeRig.Subscribe(more: "\"cursor\":\"" + now + "\""))).Body);

        Assert.Equal(from, kept);
        Assert.NotEqual(from, now);
        Assert.Equal(now, head);
    }

    [Fact(DisplayName = "[UC-045] [APIL-118 AC4] a source that answers occurrences from now keeps its own position "
                        + "and its truncation")]
    public async Task A_source_that_answers_from_now()
    {
        using var rig = new IntakeRig(source: new EagerSource());

        var reply = await rig.SubscribeAsync();

        Assert.Equal("next", Cursor(reply.Body));
        Assert.True(Result(reply.Body).GetProperty("truncated").GetBoolean());
    }

    [Theory(DisplayName = "[UC-045] [APIL-118 AC5] the grant is the asked or default ttlMs inside the bounds")]
    [InlineData("", 3600000)]
    [InlineData("\"ttlMs\":120000", 120000)]
    [InlineData("\"ttlMs\":1", 60000)]
    [InlineData("\"ttlMs\":999999999999", 86400000)]
    [InlineData("\"ttlMs\":null", 86400000)]
    public async Task The_grant(string member, int granted)
    {
        using var rig = new IntakeRig();

        var reply = await rig.SubscribeAsync(IntakeRig.Subscribe(more: member));

        Assert.Equal(
            Start.AddMilliseconds(granted), Result(reply.Body).GetProperty("refreshBefore").GetDateTimeOffset());
    }

    [Fact(DisplayName = "[UC-045] [APIL-118 AC5] a durable store is granted no expiry, and keeps it")]
    public async Task No_expiry_with_a_durable_store()
    {
        using var rig = new IntakeRig(new DurableStore());
        var parameters = IntakeRig.Subscribe(more: "\"ttlMs\":null");

        var reply = await rig.SubscribeAsync(parameters);
        rig.Clock.Advance(TimeSpan.FromDays(30));
        await rig.SubscribeAsync(parameters);

        Assert.Equal(JsonValueKind.Null, Result(reply.Body).GetProperty("refreshBefore").ValueKind);
        Assert.Single(rig.Endpoint.Requests);
        Assert.Null(Assert.Single(await rig.HeldAsync()).RefreshBefore);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-118 AC5] an expired subscription is gone: it is verified again")]
    public async Task An_expired_subscription_is_verified_again()
    {
        using var rig = new IntakeRig();
        await rig.SubscribeAsync();
        rig.Clock.Advance(TimeSpan.FromHours(1));

        await rig.SubscribeAsync();

        Assert.Equal(2, rig.Endpoint.Requests.Count);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-118 AC2] events/subscribe and events/unsubscribe need Mcp-Name equal "
                          + "to params.name")]
    [InlineData("events/subscribe")]
    [InlineData("events/unsubscribe")]
    public async Task The_name_header(string method)
    {
        using var rig = new IntakeRig();
        var subscribe = method == McpEventsSubscribe.Method;
        var handler = subscribe
            ? new McpModernHandler(McpEventsSubscribe.HandleAsync)
            : McpEventsUnsubscribe.HandleAsync;
        var body = Request(method, subscribe ? IntakeRig.Subscribe() : IntakeRig.Unsubscribe());

        var missing = await EraRig.NamedAsync(rig.Services, method, handler, body, []);
        var differing = await EraRig.NamedAsync(rig.Services, method, handler, body, ["polled"]);
        var repeated = await EraRig.NamedAsync(rig.Services, method, handler, body, ["orders", "orders"]);

        Assert.Equal((400, 400, 400), (missing.Status, differing.Status, repeated.Status));
        Assert.Contains("\"code\":-32020", repeated.Body, StringComparison.Ordinal);
        Assert.Empty(await rig.HeldAsync());
        Assert.Contains("\"code\":-32020", missing.Body, StringComparison.Ordinal);
        Assert.Contains("\"code\":-32020", differing.Body, StringComparison.Ordinal);
        Assert.Empty(rig.Endpoint.Requests);
    }

    private static string Id(string body) => Result(body).GetProperty("id").GetString()!;

    private static async Task<string> RefusedAsync(string parameters)
    {
        using var rig = new IntakeRig();

        var reply = await rig.SubscribeAsync(parameters);

        Assert.Equal(400, reply.Status);
        Assert.Contains("\"code\":-32602,", reply.Body, StringComparison.Ordinal);
        Assert.Empty(rig.Endpoint.Requests);
        Assert.Empty(await rig.HeldAsync());
        return reply.Body;
    }
}
