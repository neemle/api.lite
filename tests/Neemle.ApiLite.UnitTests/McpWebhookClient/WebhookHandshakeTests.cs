using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class WebhookHandshakeTests
{
    private const string Secret = "whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw";
    private const string Subscription = "sub_0123456789abcdef";
    private const string FirstChallenge = "AQEBAQEBAQEBAQEBAQEBAQ";
    private static readonly Uri Callback = new("https://callback.example/hook");

    private sealed class CountingRandom : McpRandomSource
    {
        private byte draws;

        internal override void Fill(Span<byte> destination) => destination.Fill(++draws);
    }

    private sealed class ScriptedClient(Func<McpWebhookRequest, McpWebhookResponse> answer) : IMcpWebhookClient
    {
        internal List<McpWebhookRequest> Requests { get; } = [];

        public Task<McpWebhookResponse> SendAsync(
            McpWebhookRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(answer(request));
        }
    }

    private sealed class RefusingWrapper(IMcpWebhookClient inner, Uri refused) : IMcpWebhookClient
    {
        public Task<McpWebhookResponse> SendAsync(
            McpWebhookRequest request, CancellationToken cancellationToken = default) =>
            request.Url == refused
                ? Task.FromResult(new McpWebhookResponse(McpWebhookOutcome.ConnectionRefused))
                : inner.SendAsync(request, cancellationToken);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-171 AC3] the verification is a signed POST of a fresh 16-byte challenge")]
    public async Task The_verification_request()
    {
        var clock = new ManualTimeProvider();
        var client = new ScriptedClient(_ => new(McpWebhookOutcome.Timeout));

        await VerifyAsync(client, clock);

        var request = Assert.Single(client.Requests);
        var headers = request.Headers.ToDictionary(header => header.Key, header => header.Value);
        var stamp = clock.GetUtcNow().ToUnixTimeSeconds();
        Assert.Equal(Callback, request.Url);
        Assert.Equal(4096, request.ResponseLimit);
        Assert.Equal(
            "{\"type\":\"verification\",\"challenge\":\"" + FirstChallenge + "\"}",
            Encoding.UTF8.GetString(request.Body.Span));
        Assert.Equal(4, headers.Count);
        Assert.Equal("msg_AgICAgICAgICAgICAgICAg", headers["webhook-id"]);
        Assert.Equal(stamp.ToString(CultureInfo.InvariantCulture), headers["webhook-timestamp"]);
        Assert.Equal(Subscription, headers["X-MCP-Subscription-Id"]);
        Assert.True(McpWebhookVerifier.Verify(
            new McpWebhookSigner(Secret), headers["webhook-id"], stamp, request.Body.Span,
            headers["webhook-signature"], clock));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-171 AC3] only a 2xx JSON object with the same challenge verifies")]
    [InlineData(200, "{\"challenge\":\"#\"}", null)]
    [InlineData(299, "{\"other\":1,\"challenge\":\"#\"}", null)]
    [InlineData(199, "{\"challenge\":\"#\"}", "challenge_failed")]
    [InlineData(300, "{\"challenge\":\"#\"}", "challenge_failed")]
    [InlineData(404, "{\"challenge\":\"#\"}", "challenge_failed")]
    [InlineData(500, "{\"challenge\":\"#\"}", "challenge_failed")]
    [InlineData(200, "{\"challenge\":\"wrong\"}", "challenge_failed")]
    [InlineData(200, "{\"challenge\":7}", "challenge_failed")]
    [InlineData(200, "{\"challenge\":null}", "challenge_failed")]
    [InlineData(200, "{\"challenge\":\"\\ud800\"}", "challenge_failed")]
    [InlineData(200, "{}", "challenge_failed")]
    [InlineData(200, "[\"#\"]", "challenge_failed")]
    [InlineData(200, "#", "challenge_failed")]
    [InlineData(200, "", "challenge_failed")]
    public async Task The_echo_decides(int status, string answer, string? reason)
    {
        var body = Encoding.UTF8.GetBytes(answer.Replace("#", FirstChallenge, StringComparison.Ordinal));
        var client = new ScriptedClient(_ => new(McpWebhookOutcome.Answered, status, body));

        Assert.Equal(reason, await VerifyAsync(client));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-171 AC3] an echo in an answer of more than 4096 bytes does not verify")]
    [InlineData(4096, null)]
    [InlineData(4097, "challenge_failed")]
    public async Task A_long_answer_does_not_verify(int length, string? reason)
    {
        var body = Encoding.UTF8.GetBytes(("{\"challenge\":\"" + FirstChallenge + "\"}").PadRight(length));
        var client = new ScriptedClient(_ => new(McpWebhookOutcome.Answered, 200, body));

        Assert.Equal(reason, await VerifyAsync(client));
    }

    [Theory(DisplayName = "[UC-045] [APIL-171 AC3] each outcome without an answer has its reason")]
    [InlineData(McpWebhookOutcome.ConnectionRefused, "connection_refused")]
    [InlineData(McpWebhookOutcome.Timeout, "timeout")]
    [InlineData(McpWebhookOutcome.TlsError, "tls_error")]
    [InlineData((McpWebhookOutcome)99, "connection_refused")]
    public async Task Each_outcome_has_its_reason(McpWebhookOutcome outcome, string reason)
    {
        var client = new ScriptedClient(_ => new(outcome));

        Assert.Equal(reason, await VerifyAsync(client));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-171 AC1] a client that throws is a refused connection")]
    public async Task A_client_that_throws_is_a_refused_connection()
    {
        var client = new ScriptedClient(_ => throw new InvalidOperationException("broken client"));

        Assert.Equal("connection_refused", await VerifyAsync(client));
    }

    [Fact(DisplayName = "[UC-045] [APIL-171 AC1] a client that throws after the caller gave up is a cancellation")]
    public async Task A_cancelled_verification_is_cancelled()
    {
        var client = new ScriptedClient(_ => throw new InvalidOperationException("broken client"));

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => VerifyAsync(client, token: new CancellationToken(canceled: true)));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-171 AC3] over TLS an endpoint that echoes the challenge is verified")]
    public async Task An_echoing_endpoint_is_verified()
    {
        using var tls = LoopbackTls.Create();
        await using var endpoint = await WebhookEndpoint.StartAsync(tls);
        using var client = new McpWebhookHttpClient(new McpOptions(), tls.Validate);

        var reason = await VerifyAsync(client, url: endpoint.Url);

        Assert.Null(reason);
        Assert.Equal(FirstChallenge, WebhookEndpoint.Challenge(Assert.Single(endpoint.Hits).Body));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-171 AC3] over TLS an echo padded past 4096 bytes does not verify")]
    public async Task A_padded_echo_over_tls_does_not_verify()
    {
        using var tls = LoopbackTls.Create();
        await using var endpoint = await WebhookEndpoint.StartAsync(tls, (context, hit) =>
            context.Response.WriteAsync(
                ("{\"challenge\":\"" + WebhookEndpoint.Challenge(hit.Body) + "\"}").PadRight(5000)));
        using var client = new McpWebhookHttpClient(new McpOptions(), tls.Validate);

        Assert.Equal("challenge_failed", await VerifyAsync(client, url: endpoint.Url));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-171 AC1] a wrapper that refuses a URL leaves the endpoint unasked")]
    public async Task A_wrapper_that_refuses_a_url_sends_nothing()
    {
        using var tls = LoopbackTls.Create();
        await using var endpoint = await WebhookEndpoint.StartAsync(tls);
        using var inner = new McpWebhookHttpClient(new McpOptions(), tls.Validate);

        var reason = await VerifyAsync(new RefusingWrapper(inner, endpoint.Url), url: endpoint.Url);

        Assert.Equal("connection_refused", reason);
        Assert.Empty(endpoint.Hits);
    }

    [Fact(DisplayName = "[UC-045] [APIL-171 AC1] the default client is registered")]
    public void The_default_client_is_registered()
    {
        using var provider = new ServiceCollection().AddLogging().AddApiLite().BuildServiceProvider();

        Assert.IsType<McpWebhookHttpClient>(provider.GetRequiredService<IMcpWebhookClient>());
    }

    [Theory(DisplayName = "[UC-045] [APIL-171 AC1] a host client wins, registered before or after the library")]
    [InlineData(true)]
    [InlineData(false)]
    public void A_host_client_wins(bool before)
    {
        var mine = new ScriptedClient(_ => new(McpWebhookOutcome.Timeout));
        var services = new ServiceCollection().AddLogging();
        if (before) services.AddSingleton<IMcpWebhookClient>(mine);
        services.AddApiLite();
        if (!before) services.AddSingleton<IMcpWebhookClient>(mine);
        using var provider = services.BuildServiceProvider();

        Assert.Same(mine, provider.GetRequiredService<IMcpWebhookClient>());
    }

    private static Task<string?> VerifyAsync(
        IMcpWebhookClient client, TimeProvider? clock = null, Uri? url = null, CancellationToken token = default) =>
        McpWebhookHandshake.VerifyAsync(
            client, new McpWebhookSigner(Secret), new CountingRandom(), clock ?? new ManualTimeProvider(),
            url ?? Callback, Subscription, token);
}
