using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using static Neemle.ApiLite.Tests.DeliveryRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OwnershipTests
{
    // Verifies like any endpoint and then holds every occurrence until the attempt is cancelled.
    private sealed class HangingClient : IMcpWebhookClient
    {
        internal List<McpWebhookRequest> Held { get; } = [];

        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<McpWebhookResponse> SendAsync(
            McpWebhookRequest request, CancellationToken cancellationToken = default)
        {
            if (!Body(request).Contains("eventId", StringComparison.Ordinal))
                return new(McpWebhookOutcome.Answered, 200, request.Body);
            lock (Held) Held.Add(request);
            Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new(McpWebhookOutcome.Timeout);
        }
    }

    private sealed class Lines : ILoggerProvider, ILogger
    {
        internal ConcurrentQueue<string> Written { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Written.Enqueue(formatter(state, exception) + exception);

        public void Dispose()
        {
        }
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-177 AC1] two instances over one store deliver an occurrence once; the one "
                        + "without the claim sends nothing")]
    public async Task One_owner()
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        var other = new McpWebhookDelivery(rig.Services, McpRandomSource.Default);
        rig.Endpoint.Answer = _ => Status(500);

        var passes = await rig.Delivery.ScanAsync(CancellationToken.None);
        await rig.RetryWaitAsync();
        await Task.WhenAll(await other.ScanAsync(CancellationToken.None)).WaitAsync(Bound);
        var whileHeld = rig.Endpoint.Requests.Count;
        rig.Endpoint.Answer = _ => Status(200);
        rig.Clock.Manual.Advance(TimeSpan.FromSeconds(2));
        await rig.DrainAsync(Task.WhenAll(passes));
        await Task.WhenAll(await other.ScanAsync(CancellationToken.None)).WaitAsync(Bound);

        Assert.Equal(1, whileHeld);
        Assert.Equal(2, rig.Endpoint.Requests.Count);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-177 AC2] before every attempt the subscription is read: removed or "
                          + "expired gets nothing and no retry")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Gone_before_a_retry(bool removed)
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        var held = Assert.Single(await rig.HeldAsync());
        rig.Endpoint.Answer = _ => Status(500);

        var passes = await rig.Delivery.ScanAsync(CancellationToken.None);
        var wait = await rig.RetryWaitAsync();
        // Expiry is set on the record: the manual clock fires every retry on its way, so it cannot jump past the grant.
        if (removed) await rig.Store.RemoveAsync(held.Id);
        else await rig.Store.SaveAsync(held with { RefreshBefore = rig.Clock.GetUtcNow() });
        rig.Clock.Manual.Advance(wait);
        await rig.DrainAsync(Task.WhenAll(passes));

        Assert.Single(rig.Endpoint.Requests);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-177 AC2] a secret a refresh replaced signs the next attempt")]
    public async Task A_replaced_secret()
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        var held = Assert.Single(await rig.HeldAsync());
        var replaced = Enumerable.Repeat((byte)7, 32).ToArray();
        rig.Endpoint.Answer = _ => Status(rig.Endpoint.Requests.Count < 2 ? 500 : 200);

        var passes = await rig.Delivery.ScanAsync(CancellationToken.None);
        var wait = await rig.RetryWaitAsync();
        await rig.Store.SaveAsync(held with { Secret = "whsec_" + Convert.ToBase64String(replaced) });
        rig.Clock.Manual.Advance(wait);
        await rig.DrainAsync(Task.WhenAll(passes));

        var last = rig.Endpoint.Requests[1];
        var signed = Header(last, "webhook-id") + "." + Header(last, "webhook-timestamp") + "." + Body(last);
        Assert.Equal(
            "v1," + Convert.ToBase64String(HMACSHA256.HashData(replaced, Encoding.UTF8.GetBytes(signed))),
            Header(last, "webhook-signature"));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-177 AC3] a refresh or a removal during a message keeps its word on the "
                          + "position, and the pass ends")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Moved_during_a_message(bool removed)
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        await rig.Publish("evt_2");
        var held = Assert.Single(await rig.HeldAsync());
        rig.Endpoint.Answer = request =>
        {
            _ = removed
                ? rig.Store.RemoveAsync(held.Id)
                : rig.Store.SaveAsync(held with { Cursor = "elsewhere" });
            return Status(200);
        };

        await rig.DeliverAsync();

        Assert.Single(rig.Endpoint.Requests);
        Assert.Equal(
            removed ? Array.Empty<string>() : ["elsewhere"], (await rig.HeldAsync()).Select(x => x.Cursor));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-177 AC3] [APIL-177 AC4] shutdown aborts the attempt in flight, keeps the "
                        + "position before it, frees the claim and writes the secret nowhere")]
    public async Task Shutdown()
    {
        var client = new HangingClient();
        using var lines = new Lines();
        using var rig = new DeliveryRig(client: client, logs: lines);
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        var before = Assert.Single(await rig.HeldAsync());
        using var stopping = new CancellationTokenSource();

        var passes = await rig.Delivery.ScanAsync(stopping.Token);
        await client.Started.Task.WaitAsync(Bound);
        await stopping.CancelAsync();
        await Task.WhenAll(passes).WaitAsync(Bound);

        Assert.Single(client.Held);
        Assert.Equal(before.Cursor, Assert.Single(await rig.HeldAsync()).Cursor);
        Assert.NotNull(await rig.Store.TryClaimAsync(before.Id));
        Assert.DoesNotContain(lines.Written, line => line.Contains(IntakeRig.Secret, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-177 AC3] after shutdown nothing more is sent, also by a client that "
                        + "ignores its token, and the unsent message is kept")]
    public async Task Nothing_is_sent_after_shutdown()
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        await rig.Publish("evt_2");
        using var stopping = new CancellationTokenSource();
        // The endpoint double looks at no token: it answers whatever it is sent, cancelled or not.
        rig.Endpoint.Answer = _ =>
        {
            stopping.Cancel();
            return Status(200);
        };

        await Task.WhenAll(await rig.Delivery.ScanAsync(stopping.Token)).WaitAsync(Bound);
        var untilStopped = rig.Endpoint.Requests.Count;
        rig.Endpoint.Answer = _ => Status(200);
        await rig.DeliverAsync();

        Assert.Equal(1, untilStopped);
        Assert.Equal(2, rig.Endpoint.Requests.Count);
        Assert.Contains("evt_2", Body(rig.Endpoint.Requests[1]), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-177 AC3] an unsubscribe aborts the attempt in flight")]
    public async Task Unsubscribe_during_an_attempt()
    {
        var client = new HangingClient();
        using var rig = new DeliveryRig(client: client);
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");

        var passes = await rig.Delivery.ScanAsync(CancellationToken.None);
        await client.Started.Task.WaitAsync(Bound);
        var reply = await UnsubscribeAsync(rig);
        await Task.WhenAll(passes).WaitAsync(Bound);

        Assert.Contains("\"resultType\":\"complete\"", reply, StringComparison.Ordinal);
        Assert.Single(client.Held);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-177 AC3] an unsubscribe during a retry wait cancels the retry")]
    public async Task Unsubscribe_during_a_wait()
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        rig.Endpoint.Answer = _ => Status(500);

        var passes = await rig.Delivery.ScanAsync(CancellationToken.None);
        await rig.RetryWaitAsync();
        await UnsubscribeAsync(rig);
        await Task.WhenAll(passes).WaitAsync(Bound);
        rig.Clock.Manual.Advance(TimeSpan.FromHours(1));

        Assert.Single(rig.Endpoint.Requests);
    }

    private static async Task<string> UnsubscribeAsync(DeliveryRig rig)
    {
        var context = new DefaultHttpContext { RequestServices = rig.Services };
        rig.Services.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
        var request = PollWire.Request("events/unsubscribe", IntakeRig.Unsubscribe());
        return (await McpDispatch.CallAsync(context, request, IntakeRig.User)).Body;
    }
}
