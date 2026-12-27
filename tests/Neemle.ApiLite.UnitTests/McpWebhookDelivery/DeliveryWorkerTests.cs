using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;
using static Neemle.ApiLite.Tests.DeliveryRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DeliveryWorkerTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    // Answers each read as the test says and keeps what was asked.
    private sealed class ScriptedSource : IMcpEventSource
    {
        internal List<McpEventRead> Reads { get; } = [];

        internal Func<McpEventRead, McpEventBatch> Answer { get; set; } =
            read => new([], read.Cursor ?? "c0", false, false);

        public ValueTask<McpEventOccurrence> PublishAsync(
            McpEventPublication publication, CancellationToken cancellationToken = default) => default;

        public ValueTask<McpEventBatch> ReadAsync(McpEventRead read, CancellationToken cancellationToken = default)
        {
            Reads.Add(read);
            return ValueTask.FromResult(Answer(read));
        }
    }

    // A store that lists what has expired, can lose a subscription between the list and the read, and can fail to list.
    private sealed class FaultyStore : IMcpWebhookStore
    {
        private readonly InMemoryMcpWebhookStore inner = new();

        internal bool Hides { get; set; }

        internal bool Breaks { get; set; }

        public bool IsDurable => false;

        public ValueTask<McpWebhookSubscription?> FindAsync(
            string id, CancellationToken cancellationToken = default) =>
            Hides ? default : inner.FindAsync(id, cancellationToken);

        public ValueTask SaveAsync(
            McpWebhookSubscription subscription, CancellationToken cancellationToken = default) =>
            inner.SaveAsync(subscription, cancellationToken);

        public ValueTask RemoveAsync(string id, CancellationToken cancellationToken = default) =>
            inner.RemoveAsync(id, cancellationToken);

        public ValueTask<IReadOnlyList<McpWebhookSubscription>> ListActiveAsync(
            DateTimeOffset now, CancellationToken cancellationToken = default) =>
            Breaks
                ? throw new InvalidOperationException("no store")
                : inner.ListActiveAsync(DateTimeOffset.MinValue, cancellationToken);

        public ValueTask<bool> SaveCursorAsync(
            string id, string expected, string cursor, CancellationToken cancellationToken = default) =>
            inner.SaveCursorAsync(id, expected, cursor, cancellationToken);

        public ValueTask<bool> RemoveRevisionAsync(
            string id, string revision, CancellationToken cancellationToken = default) =>
            inner.RemoveRevisionAsync(id, revision, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryClaimAsync(string id, CancellationToken cancellationToken = default) =>
            inner.TryClaimAsync(id, cancellationToken);
    }

    private sealed class CountingStage : IAdmissionStage
    {
        internal int Asked { get; private set; }

        public ValueTask<bool> AdmitAsync(HttpContext ctx)
        {
            Asked++;
            return ValueTask.FromResult(true);
        }
    }

    // Lets a test act just before a move or a conditional removal reaches the store, as another request would.
    private sealed class RacedStore : IMcpWebhookStore
    {
        private readonly InMemoryMcpWebhookStore inner = new();

        internal Func<Task> BeforeWrite { get; set; } = () => Task.CompletedTask;

        public bool IsDurable => false;

        public ValueTask<McpWebhookSubscription?> FindAsync(
            string id, CancellationToken cancellationToken = default) =>
            inner.FindAsync(id, cancellationToken);

        public ValueTask SaveAsync(
            McpWebhookSubscription subscription, CancellationToken cancellationToken = default) =>
            inner.SaveAsync(subscription, cancellationToken);

        public ValueTask RemoveAsync(string id, CancellationToken cancellationToken = default) =>
            inner.RemoveAsync(id, cancellationToken);

        public ValueTask<IReadOnlyList<McpWebhookSubscription>> ListActiveAsync(
            DateTimeOffset now, CancellationToken cancellationToken = default) =>
            inner.ListActiveAsync(now, cancellationToken);

        public async ValueTask<bool> SaveCursorAsync(
            string id, string expected, string cursor, CancellationToken cancellationToken = default)
        {
            await BeforeWrite();
            return await inner.SaveCursorAsync(id, expected, cursor, cancellationToken);
        }

        public async ValueTask<bool> RemoveRevisionAsync(
            string id, string revision, CancellationToken cancellationToken = default)
        {
            await BeforeWrite();
            return await inner.RemoveRevisionAsync(id, revision, cancellationToken);
        }

        public ValueTask<IAsyncDisposable?> TryClaimAsync(string id, CancellationToken cancellationToken = default) =>
            inner.TryClaimAsync(id, cancellationToken);
    }

    // A scoped store that answers every later read of an id as it answered the first.
    private sealed class CachingStore(InMemoryMcpWebhookStore shared) : IMcpWebhookStore
    {
        private readonly Dictionary<string, McpWebhookSubscription?> read = new(StringComparer.Ordinal);

        public bool IsDurable => false;

        public async ValueTask<McpWebhookSubscription?> FindAsync(
            string id, CancellationToken cancellationToken = default)
        {
            if (!read.TryGetValue(id, out var found)) read[id] = found = await shared.FindAsync(id, cancellationToken);
            return found;
        }

        public ValueTask SaveAsync(
            McpWebhookSubscription subscription, CancellationToken cancellationToken = default) =>
            shared.SaveAsync(subscription, cancellationToken);

        public ValueTask RemoveAsync(string id, CancellationToken cancellationToken = default) =>
            shared.RemoveAsync(id, cancellationToken);

        public ValueTask<IReadOnlyList<McpWebhookSubscription>> ListActiveAsync(
            DateTimeOffset now, CancellationToken cancellationToken = default) =>
            shared.ListActiveAsync(now, cancellationToken);

        public ValueTask<bool> SaveCursorAsync(
            string id, string expected, string cursor, CancellationToken cancellationToken = default) =>
            shared.SaveCursorAsync(id, expected, cursor, cancellationToken);

        public ValueTask<bool> RemoveRevisionAsync(
            string id, string revision, CancellationToken cancellationToken = default) =>
            shared.RemoveRevisionAsync(id, revision, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryClaimAsync(string id, CancellationToken cancellationToken = default) =>
            shared.TryClaimAsync(id, cancellationToken);
    }

    private static McpEventOccurrence Occurrence(string id, string cursor) =>
        new(id, "orders", Start, EventSourceRig.Json("{}"), cursor);

    [Fact(DisplayName = "[UC-045] [APIL-120 AC7] a truncated read sends a signed gap message before the remaining "
                        + "occurrences, and a read with more is read on")]
    public async Task A_gap_and_more()
    {
        var source = new ScriptedSource();
        using var rig = new DeliveryRig(source: source);
        await rig.SubscribeAsync();
        source.Answer = read => read.Cursor == "c0"
            ? new([Occurrence("evt_1", "c1")], "c1", true, true)
            : new([Occurrence("evt_2", "c2")], "c2", false, false);

        await rig.DeliverAsync();

        var sent = rig.Endpoint.Requests;
        Assert.Equal(3, sent.Count);
        Assert.Equal("{\"type\":\"gap\",\"cursor\":\"c0\"}", Body(sent[0]));
        Assert.StartsWith("msg_gap_", Header(sent[0], "webhook-id"), StringComparison.Ordinal);
        Assert.Contains("evt_1", Body(sent[1]), StringComparison.Ordinal);
        Assert.Contains("evt_2", Body(sent[2]), StringComparison.Ordinal);
        Assert.Equal("c2", Assert.Single(await rig.HeldAsync()).Cursor);
    }

    [Fact(DisplayName = "[UC-045] [APIL-120 AC7] a gap with nothing after it moves the position, and an empty read "
                        + "that says there is more ends the pass")]
    public async Task A_gap_alone()
    {
        var source = new ScriptedSource();
        using var rig = new DeliveryRig(source: source);
        await rig.SubscribeAsync();
        source.Answer = _ => new([], "c5", true, true);

        await rig.DeliverAsync();

        Assert.Equal("{\"type\":\"gap\",\"cursor\":\"c5\"}", Body(Assert.Single(rig.Endpoint.Requests)));
        Assert.Equal("c5", Assert.Single(await rig.HeldAsync()).Cursor);
        Assert.Equal(2, source.Reads.Count);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-120 AC6] delivery gives the gate and the source the stored arguments and "
                        + "asks no admission stage")]
    public async Task The_stored_arguments()
    {
        var source = new ScriptedSource();
        var stage = new CountingStage();
        using var rig = new DeliveryRig(
            source: source, register: services => services.AddSingleton<IAdmissionStage>(stage));
        await rig.SubscribeAsync(more: "\"arguments\":{\"region\":\"eu\"}");
        var asked = stage.Asked;
        source.Reads.Clear();
        source.Answer = _ => new([Occurrence("evt_1", "c1")], "c1", false, false);

        await rig.DeliverAsync();

        var held = Assert.Single(await rig.HeldAsync());
        Assert.Equal("{\"region\":\"eu\"}", held.Arguments);
        Assert.NotEmpty(rig.Asked);
        Assert.All(rig.Asked, call => Assert.Equal(held.Arguments, call.Arguments.GetRawText()));
        Assert.NotEmpty(source.Reads);
        Assert.All(source.Reads, read => Assert.Equal(held.Arguments, read.Arguments?.GetRawText()));
        Assert.Single(rig.Endpoint.Requests);
        Assert.Equal((1, 1), (asked, stage.Asked));
    }

    [Fact(DisplayName = "[UC-045] [APIL-120 AC4] [APIL-120 AC7] a gap message keeps its id across retries and is "
                        + "signed over the bytes sent")]
    public async Task A_retried_gap()
    {
        var source = new ScriptedSource();
        using var rig = new DeliveryRig(source: source);
        await rig.SubscribeAsync();
        source.Answer = _ => new([], "c5", true, false);
        rig.Endpoint.Answer = _ => Status(rig.Endpoint.Requests.Count < 3 ? 500 : 204);

        await rig.DeliverAsync();

        var sent = rig.Endpoint.Requests;
        Assert.Equal(3, sent.Count);
        Assert.StartsWith("msg_gap_", Header(sent[0], "webhook-id"), StringComparison.Ordinal);
        Assert.Single(sent.Select(request => Header(request, "webhook-id")).Distinct());
        Assert.All(sent, request =>
        {
            Assert.Equal("{\"type\":\"gap\",\"cursor\":\"c5\"}", Body(request));
            Assert.Equal(DeliveryTests.Signature(request), Header(request, "webhook-signature"));
        });
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-120 AC6] [APIL-120 AC7] a refused gap message is the terminated one")]
    public async Task A_refused_gap()
    {
        var source = new ScriptedSource();
        using var rig = new DeliveryRig(source: source);
        await rig.SubscribeAsync();
        source.Answer = _ => new([Occurrence("evt_1", "c1")], "c1", true, false);
        rig.Admits = false;

        await rig.DeliverAsync();

        Assert.Contains("\"type\":\"terminated\"", Body(Assert.Single(rig.Endpoint.Requests)), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-045] [APIL-120 AC8] a store and a source registered as scoped are asked in a scope of "
                        + "the delivery's own, and it delivers")]
    public async Task Scoped_ports()
    {
        var store = new InMemoryMcpWebhookStore();
        var source = new ScriptedSource
        {
            Answer = read => read.Cursor == "c0"
                ? new([Occurrence("evt_1", "c1")], "c1", false, false)
                : new([], read.Cursor ?? "c0", false, false),
        };
        using var rig = new DeliveryRig(register: collection =>
        {
            collection.AddScoped<IMcpWebhookStore>(_ => store);
            collection.AddScoped<IMcpEventSource>(_ => source);
        });
        await rig.SubscribeAsync();

        await rig.DeliverAsync();

        Assert.Contains("evt_1", Body(Assert.Single(rig.Endpoint.Requests)), StringComparison.Ordinal);
        Assert.Equal("c1", Assert.Single(await store.ListActiveAsync(rig.Clock.GetUtcNow())).Cursor);
    }

    [Theory(DisplayName = "[UC-045] [APIL-120 AC1] the age limit grows by the time since it was asked, up to "
                          + "EventMaxAgeMsBound, so a later look leaves out nothing published since")]
    [InlineData(86_400_000, 35)]
    [InlineData(20_000, 20)]
    public async Task The_age_limit_grows(int bound, int seconds)
    {
        var source = new ScriptedSource();
        using var rig = new DeliveryRig(source: source, configure: options => options.EventMaxAgeMsBound = bound);
        await rig.SubscribeAsync(more: "\"maxAgeMs\":5000");
        rig.Clock.Manual.Advance(TimeSpan.FromSeconds(30));

        await rig.DeliverAsync();

        Assert.Equal(TimeSpan.FromSeconds(seconds), source.Reads[^1].MaxAge);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-120 AC8] a stop during the last attempt, answered by a client that does "
                        + "not throw, drops nothing and keeps the position")]
    public async Task A_stop_the_client_does_not_throw_on()
    {
        using var rig = new DeliveryRig(configure: options => options.WebhookMaxAttempts = 1);
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        var before = Assert.Single(await rig.HeldAsync()).Cursor;
        using var stopping = new CancellationTokenSource();
        rig.Endpoint.Answer = _ =>
        {
            stopping.Cancel();
            return new(McpWebhookOutcome.ConnectionRefused);
        };

        await Task.WhenAll(await rig.Delivery.ScanAsync(stopping.Token)).WaitAsync(Bound);

        Assert.Equal(0, rig.Delivery.Dropped);
        Assert.Equal(before, Assert.Single(await rig.HeldAsync()).Cursor);
    }

    [Fact(DisplayName = "[UC-045] [APIL-120 AC1] the age limit of a subscription applies to its replay only")]
    public async Task The_age_limit()
    {
        var source = new ScriptedSource();
        using var rig = new DeliveryRig(source: source);
        await rig.SubscribeAsync(more: "\"maxAgeMs\":5000");
        source.Answer = _ => new([Occurrence("evt_1", "c1")], "c1", false, false);

        await rig.DeliverAsync();
        await rig.DeliverAsync();

        Assert.Equal(TimeSpan.FromSeconds(5), source.Reads[1].MaxAge);
        Assert.Null(source.Reads[2].MaxAge);
        Assert.Equal("c1", source.Reads[2].Cursor);
    }

    [Fact(DisplayName = "[UC-045] [APIL-120 AC8] a source that throws keeps the position, and the next pass delivers")]
    public async Task A_source_that_throws()
    {
        var source = new ScriptedSource();
        using var rig = new DeliveryRig(source: source);
        await rig.SubscribeAsync();
        source.Answer = _ => throw new InvalidOperationException("source down");

        await rig.DeliverAsync();
        var kept = Assert.Single(await rig.HeldAsync()).Cursor;
        source.Answer = _ => new([Occurrence("evt_1", "c1")], "c1", false, false);
        await rig.DeliverAsync();

        Assert.Equal("c0", kept);
        Assert.Single(rig.Endpoint.Requests);
    }

    [Fact(DisplayName = "[UC-045] [APIL-120 AC1] [APIL-120 AC8] an expired or vanished subscription is passed over, "
                        + "and a store that cannot list is asked again")]
    public async Task A_faulty_store()
    {
        var store = new FaultyStore();
        using var rig = new DeliveryRig(store);
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");

        store.Breaks = true;
        var none = await rig.Delivery.ScanAsync(CancellationToken.None);
        store.Breaks = false;
        store.Hides = true;
        await rig.DeliverAsync();
        store.Hides = false;
        rig.Clock.Manual.Advance(TimeSpan.FromHours(2));
        await rig.DeliverAsync();

        Assert.Empty(none);
        Assert.Empty(rig.Endpoint.Requests);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-177] a refresh that lands before the move keeps its own position")]
    public async Task A_refresh_before_the_move()
    {
        var source = new ScriptedSource();
        var store = new RacedStore();
        using var rig = new DeliveryRig(store, source);
        await rig.SubscribeAsync();
        source.Answer = read => read.Cursor is null
            ? new([], "refreshed", false, false)
            : new([Occurrence("evt_1", "c1")], "c1", false, false);
        store.BeforeWrite = () => rig.SubscribeAsync();

        await rig.DeliverAsync();

        Assert.Equal("refreshed", Assert.Single(await rig.HeldAsync()).Cursor);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-177] a refresh during a gap with no occurrence after it keeps its own "
                        + "position")]
    public async Task A_refresh_during_a_lone_gap()
    {
        var source = new ScriptedSource();
        using var rig = new DeliveryRig(source: source);
        await rig.SubscribeAsync();
        var held = Assert.Single(await rig.HeldAsync());
        source.Answer = _ => new([], "c5", true, false);
        rig.Endpoint.Answer = request =>
        {
            _ = rig.Store.SaveAsync(held with { Cursor = "refreshed" }).AsTask();
            return Status(200);
        };

        await rig.DeliverAsync();

        Assert.Equal("refreshed", Assert.Single(await rig.HeldAsync()).Cursor);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-177] a refresh that lands between the check and the removal survives")]
    public async Task A_refresh_before_the_removal()
    {
        var store = new RacedStore();
        using var rig = new DeliveryRig(store);
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        var judged = Assert.Single(await rig.HeldAsync()).Revision;
        rig.Admits = false;
        store.BeforeWrite = () =>
        {
            rig.Admits = true;
            return rig.SubscribeAsync();
        };

        await rig.DeliverAsync();

        Assert.NotEqual(judged, Assert.Single(await rig.HeldAsync()).Revision);
    }

    [Theory(DisplayName = "[UC-045] [APIL-177] the claim can be taken again after a pass, one that threw included")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_claim_is_freed(bool throws)
    {
        var source = new ScriptedSource();
        using var rig = new DeliveryRig(source: source);
        await rig.SubscribeAsync();
        var id = Assert.Single(await rig.HeldAsync()).Id;
        source.Answer = _ => throws
            ? throw new InvalidOperationException("source down")
            : new McpEventBatch([Occurrence("evt_1", "c1")], "c1", false, false);

        await rig.DeliverAsync();
        await using var claim = await rig.Store.TryClaimAsync(id);

        Assert.Equal(throws ? 0 : 1, rig.Endpoint.Requests.Count);
        Assert.NotNull(claim);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-177] a scoped store that keeps what it read still shows a removal to the "
                        + "next attempt")]
    public async Task A_caching_scoped_store()
    {
        var shared = new InMemoryMcpWebhookStore();
        using var rig = new DeliveryRig(
            register: services => services.AddScoped<IMcpWebhookStore>(_ => new CachingStore(shared)));
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        var id = Assert.Single(await shared.ListActiveAsync(rig.Clock.GetUtcNow())).Id;
        rig.Endpoint.Answer = request =>
        {
            _ = shared.RemoveAsync(id).AsTask();
            return Status(500);
        };

        await rig.DeliverAsync();

        Assert.Single(rig.Endpoint.Requests);
    }

    [Fact(DisplayName = "[UC-045] [APIL-120 AC8] a subscription waiting on a retry delays no other and is not passed "
                        + "twice")]
    public async Task A_waiting_subscription_delays_no_other()
    {
        const string slow = "https://slow.example/hook";
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync(slow);
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        rig.Endpoint.Answer = request =>
        {
            if (request.Url == new Uri(slow)) return Status(500);
            delivered.TrySetResult();
            return Status(200);
        };

        var passes = await rig.Delivery.ScanAsync(CancellationToken.None);
        await delivered.Task.WaitAsync(Bound);
        await rig.Clock.Waits.Reader.ReadAsync().AsTask().WaitAsync(Bound);
        await Task.WhenAny(passes).WaitAsync(Bound);
        var waiting = Assert.Single(passes, pass => !pass.IsCompleted);
        var again = await rig.Delivery.ScanAsync(CancellationToken.None);
        rig.Endpoint.Answer = _ => Status(200);
        rig.Clock.Manual.Advance(TimeSpan.FromSeconds(2));
        await rig.DrainAsync(Task.WhenAll(passes.Concat(again)));

        Assert.Equal(2, again.Length);
        Assert.Contains(waiting, again);
    }

    [Theory(DisplayName = "[UC-045] [APIL-120 AC1] a host that does not offer webhook events runs no delivery")]
    [InlineData(false, McpEventDelivery.Webhook)]
    [InlineData(true, McpEventDelivery.Poll)]
    public async Task No_delivery_without_webhook(bool events, McpEventDelivery mode)
    {
        using var rig = new DeliveryRig(events: events, delivery: mode);
        using var worker = new McpWebhookWorker(rig.Services);

        await worker.StartAsync(CancellationToken.None);
        await worker.ExecuteTask!.WaitAsync(Bound);

        Assert.True(worker.ExecuteTask.IsCompletedSuccessfully);
    }

    [Fact(DisplayName = "[UC-045] [APIL-120 AC1] the worker of a webhook host delivers, looks again after "
                        + "WebhookReadMs and stops")]
    public async Task The_worker()
    {
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");
        rig.Endpoint.Answer = _ =>
        {
            delivered.TrySetResult();
            return Status(200);
        };
        var worker = Assert.Single(rig.Services.GetServices<IHostedService>().OfType<McpWebhookWorker>());

        await worker.StartAsync(CancellationToken.None);
        var first = await rig.Clock.Waits.Reader.ReadAsync().AsTask().WaitAsync(Bound);
        await delivered.Task.WaitAsync(Bound);
        rig.Clock.Manual.Advance(first);
        var second = await rig.Clock.Waits.Reader.ReadAsync().AsTask().WaitAsync(Bound);
        await worker.StopAsync(CancellationToken.None);
        await worker.ExecuteTask!.WaitAsync(Bound);

        Assert.Equal((TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)), (first, second));
    }

    [Fact(DisplayName = "[UC-045] [APIL-120 AC1] delivery that is already stopped looks at nothing")]
    public async Task Stopped_before_it_starts()
    {
        using var rig = new DeliveryRig();
        await rig.SubscribeAsync();
        await rig.Publish("evt_1");

        await rig.Delivery.RunAsync(new CancellationToken(canceled: true)).WaitAsync(Bound);

        Assert.Empty(rig.Endpoint.Requests);
    }
}
