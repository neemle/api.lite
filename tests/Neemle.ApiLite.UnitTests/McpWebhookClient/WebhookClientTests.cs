using System.Diagnostics;
using System.Text;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class WebhookClientTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    [Fact(DisplayName = "[SEC][UC-045] [APIL-171 AC5] the body and headers are posted as JSON, without cookies or "
                        + "credentials")]
    public async Task The_request_is_posted_as_given()
    {
        using var tls = LoopbackTls.Create();
        await using var endpoint = await WebhookEndpoint.StartAsync(tls, (context, _) =>
        {
            context.Response.Headers.SetCookie = "session=1; path=/; secure";
            return context.Response.WriteAsync("ok");
        });
        using var client = new McpWebhookHttpClient(new McpOptions(), tls.Validate);

        var first = await client.SendAsync(Request(endpoint.Url, 16));
        await client.SendAsync(Request(endpoint.Url, 16));

        Assert.Equal(McpWebhookOutcome.Answered, first.Outcome);
        Assert.Equal(200, first.Status);
        Assert.Equal("ok", Encoding.UTF8.GetString(first.Body.Span));
        Assert.Equal(2, endpoint.Hits.Count);
        Assert.All(endpoint.Hits, hit =>
        {
            Assert.Equal("{\"a\":1}", Encoding.UTF8.GetString(hit.Body));
            Assert.Equal("v", hit.Headers["x-test"]);
            Assert.Equal("application/json", hit.Headers["Content-Type"]);
            Assert.Equal("api.lite-webhook", hit.Headers["User-Agent"]);
            Assert.False(hit.Headers.ContainsKey("Cookie"));
            Assert.False(hit.Headers.ContainsKey("Authorization"));
        });
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-171 AC5] the trace context and baggage of the caller are not sent to the "
                        + "URL")]
    public async Task The_ambient_activity_is_not_sent()
    {
        using var tls = LoopbackTls.Create();
        await using var endpoint = await WebhookEndpoint.StartAsync(
            tls, (context, _) => context.Response.WriteAsync("ok"));
        using var client = new McpWebhookHttpClient(new McpOptions(), tls.Validate);
        using var activity = new Activity("caller").Start();
        activity.TraceStateString = "vendor=1";
        activity.AddBaggage("user", "42");

        await client.SendAsync(Request(endpoint.Url));

        var hit = Assert.Single(endpoint.Hits);
        Assert.Empty(hit.Headers.Keys.Intersect(
            ["traceparent", "tracestate", "baggage", "Correlation-Context", "Request-Id"],
            StringComparer.OrdinalIgnoreCase));
    }

    [Theory(DisplayName = "[UC-045] [APIL-171 AC3] no more of the answer is read than asked, plus the one byte that "
                          + "shows it did not fit")]
    [InlineData(0, "")]
    [InlineData(4, "abcde")]
    [InlineData(8, "abcdefgh")]
    public async Task The_answer_is_read_up_to_the_limit(int limit, string read)
    {
        using var tls = LoopbackTls.Create();
        await using var endpoint = await WebhookEndpoint.StartAsync(
            tls, (context, _) => context.Response.WriteAsync("abcdefgh"));
        using var client = new McpWebhookHttpClient(new McpOptions(), tls.Validate);

        var answer = await client.SendAsync(Request(endpoint.Url, limit));

        Assert.Equal((McpWebhookOutcome.Answered, read), (answer.Outcome, Encoding.UTF8.GetString(answer.Body.Span)));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-171 AC3] a refusing status stays that status when its body never ends")]
    [InlineData(500)]
    [InlineData(410)]
    public async Task A_refusal_does_not_wait_for_its_body(int status)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var tls = LoopbackTls.Create();
        await using var endpoint = await WebhookEndpoint.StartAsync(tls, async (context, _) =>
        {
            context.Response.StatusCode = status;
            await context.Response.WriteAsync("ab");
            await context.Response.Body.FlushAsync();
            await release.Task;
        });
        using var client = new McpWebhookHttpClient(new McpOptions(), tls.Validate);
        try
        {
            var answer = await client.SendAsync(Request(endpoint.Url, 4096)).WaitAsync(Bound);

            Assert.Equal(
                (McpWebhookOutcome.Answered, status, 0), (answer.Outcome, answer.Status, answer.Body.Length));
        }
        finally
        {
            release.SetResult();
        }
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-171 AC2] a redirect is not followed")]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(307)]
    [InlineData(308)]
    public async Task A_redirect_is_not_followed(int status)
    {
        using var tls = LoopbackTls.Create();
        await using var target = await WebhookEndpoint.StartAsync(tls);
        await using var endpoint = await WebhookEndpoint.StartAsync(tls, (context, _) =>
        {
            context.Response.StatusCode = status;
            context.Response.Headers.Location = target.Url.ToString();
            return Task.CompletedTask;
        });
        using var client = new McpWebhookHttpClient(new McpOptions(), tls.Validate);

        var answer = await client.SendAsync(Request(endpoint.Url));

        Assert.Equal((McpWebhookOutcome.Answered, status), (answer.Outcome, answer.Status));
        Assert.Single(endpoint.Hits);
        Assert.Empty(target.Hits);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-171 AC1] a URL that is not https is not contacted")]
    public async Task A_plain_url_is_not_contacted()
    {
        await using var endpoint = await WebhookEndpoint.StartAsync(null);
        using var client = new McpWebhookHttpClient(new McpOptions());

        var answer = await client.SendAsync(Request(endpoint.Url));

        Assert.Equal(McpWebhookOutcome.ConnectionRefused, answer.Outcome);
        Assert.Empty(endpoint.Hits);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-171 AC5] a header value with a control character fails the attempt and "
                          + "nothing is sent")]
    [InlineData("msg\r1")]
    [InlineData("msg\n1")]
    [InlineData("msg\01")]
    public async Task A_control_character_in_a_header_is_not_sent(string value)
    {
        using var tls = LoopbackTls.Create();
        await using var endpoint = await WebhookEndpoint.StartAsync(tls);
        using var client = new McpWebhookHttpClient(new McpOptions(), tls.Validate);
        var request = new McpWebhookRequest(
            endpoint.Url, [new("webhook-id", value), new("X-MCP-Subscription-Id", value)], "{}"u8.ToArray());

        var answer = await client.SendAsync(request);

        Assert.Equal(McpWebhookOutcome.ConnectionRefused, answer.Outcome);
        Assert.Empty(endpoint.Hits);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-171 AC5] the default client uses platform trust: the test certificate is "
                        + "a TLS error")]
    public async Task The_default_client_refuses_the_test_certificate()
    {
        using var tls = LoopbackTls.Create();
        await using var endpoint = await WebhookEndpoint.StartAsync(tls);
        using var client = new McpWebhookHttpClient(new McpOptions());

        var answer = await client.SendAsync(Request(endpoint.Url));

        Assert.Equal((McpWebhookOutcome.TlsError, 0), (answer.Outcome, answer.Status));
        Assert.Empty(endpoint.Hits);
    }

    [Fact(DisplayName = "[UC-045] [APIL-171 AC3] an endpoint that does not listen is a refused connection")]
    public async Task Nothing_listening_is_a_refused_connection()
    {
        var endpoint = await WebhookEndpoint.StartAsync(null);
        var closed = new UriBuilder(endpoint.Url) { Scheme = Uri.UriSchemeHttps }.Uri;
        await endpoint.DisposeAsync();
        using var client = new McpWebhookHttpClient(new McpOptions());

        var answer = await client.SendAsync(Request(closed));

        Assert.Equal(McpWebhookOutcome.ConnectionRefused, answer.Outcome);
    }

    [Fact(DisplayName = "[UC-045] [APIL-171 AC3] an answer that ends before its declared length is a refused "
                        + "connection")]
    public async Task A_cut_off_answer_is_a_refused_connection()
    {
        using var tls = LoopbackTls.Create();
        await using var endpoint = await WebhookEndpoint.StartAsync(tls, async (context, _) =>
        {
            context.Response.ContentLength = 100;
            await context.Response.WriteAsync("ab");
            await context.Response.Body.FlushAsync();
        });
        using var client = new McpWebhookHttpClient(new McpOptions(), tls.Validate);

        var answer = await client.SendAsync(Request(endpoint.Url, 4096));

        Assert.Equal(McpWebhookOutcome.ConnectionRefused, answer.Outcome);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-171 AC4] an attempt ends after WebhookTimeoutMs of the host's clock")]
    public async Task An_attempt_times_out()
    {
        var clock = new ManualTimeProvider();
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var tls = LoopbackTls.Create();
        await using var endpoint = await WebhookEndpoint.StartAsync(tls, (_, _) =>
        {
            arrived.TrySetResult();
            return release.Task;
        });
        using var client = new McpWebhookHttpClient(new McpOptions { TimeProvider = clock }, tls.Validate);

        try
        {
            var sending = client.SendAsync(Request(endpoint.Url));
            await arrived.Task.WaitAsync(Bound);
            clock.Advance(TimeSpan.FromMilliseconds(9999));
            var early = sending.IsCompleted;
            clock.Advance(TimeSpan.FromMilliseconds(1));
            var answer = await sending.WaitAsync(Bound);

            Assert.False(early);
            Assert.Equal(McpWebhookOutcome.Timeout, answer.Outcome);
        }
        finally
        {
            release.SetResult();
        }
    }

    [Fact(DisplayName = "[UC-045] [APIL-171 AC4] a caller that gives up gets its cancellation, not a timeout")]
    public async Task A_cancelled_attempt_is_cancelled()
    {
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var tls = LoopbackTls.Create();
        await using var endpoint = await WebhookEndpoint.StartAsync(tls, (_, _) =>
        {
            arrived.TrySetResult();
            return release.Task;
        });
        using var client = new McpWebhookHttpClient(new McpOptions(), tls.Validate);
        using var caller = new CancellationTokenSource();

        try
        {
            var sending = client.SendAsync(Request(endpoint.Url), caller.Token);
            await arrived.Task.WaitAsync(Bound);
            await caller.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);
        }
        finally
        {
            release.SetResult();
        }
    }

    [Fact(DisplayName = "[UC-045] [APIL-171 AC1] a missing request or missing options are refused")]
    public async Task Nulls_are_refused()
    {
        using var client = new McpWebhookHttpClient(new McpOptions());

        await Assert.ThrowsAsync<ArgumentNullException>(() => client.SendAsync(null!));
        Assert.Throws<ArgumentNullException>(() => new McpWebhookHttpClient(null!));
    }

    [Fact(DisplayName = "[UC-045] [APIL-171 AC4] WebhookTimeoutMs defaults to 10000 and is over zero")]
    public void The_timeout_option()
    {
        var options = new McpOptions();

        Assert.Equal(10000, options.WebhookTimeoutMs);
        options.WebhookTimeoutMs = 5;
        Assert.Equal(5, options.WebhookTimeoutMs);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.WebhookTimeoutMs = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.WebhookTimeoutMs = -1);
    }

    private static McpWebhookRequest Request(Uri url, int limit = 0) =>
        new(url, [new("x-test", "v")], "{\"a\":1}"u8.ToArray(), limit);
}
