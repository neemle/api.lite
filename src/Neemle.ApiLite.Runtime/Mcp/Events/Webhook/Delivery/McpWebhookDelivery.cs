using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// Delivery to the webhook subscriptions. The event source has no publish notification, so each subscription is read from
// its saved position every WebhookReadMs, one pass of a subscription at a time: the position is the backlog, and a
// message that is being retried delays its own subscription only. A pass holds the store's claim, so one instance
// delivers a subscription at a time. Delivery is at least once.
internal sealed class McpWebhookDelivery(IServiceProvider services, McpRandomSource random)
{
    private const int MaxDoublings = 20;

    private readonly Dictionary<string, Task> passes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> running = new(StringComparer.Ordinal);
    private long dropped;

    // The messages given up on: refused for good (410, 413) or out of attempts.
    internal long Dropped => Interlocked.Read(ref dropped);

    private McpOptions Options => services.GetRequiredService<ApiLiteOptions>().Mcp;

    // The application's ports may be registered as scoped, and there is no request: a scope is made for each look at
    // the store and for each pass, and everything of it is asked from that scope.
    private static IMcpWebhookStore Store(IServiceProvider pass) => pass.GetRequiredService<IMcpWebhookStore>();

    internal async Task RunAsync(CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            await ScanAsync(stopping);
            await Task.Delay(TimeSpan.FromMilliseconds(Options.WebhookReadMs), Options.TimeProvider, stopping)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        await Task.WhenAll(passes.Values);
    }

    // One look at the store: a pass for each live subscription that has none running. Answers the passes running now.
    internal async Task<Task[]> ScanAsync(CancellationToken stopping)
    {
        foreach (var done in passes.Where(pass => pass.Value.IsCompleted).Select(pass => pass.Key).ToArray())
            passes.Remove(done);
        try
        {
            await using var look = services.CreateAsyncScope();
            var active = await Store(look.ServiceProvider).ListActiveAsync(Options.TimeProvider.GetUtcNow(), stopping);
            foreach (var id in active.Select(subscription => subscription.Id).Where(id => !passes.ContainsKey(id)))
                passes.Add(id, Task.Run(() => PassAsync(id, stopping), CancellationToken.None));
        }
        catch (Exception)
        {
            // A store that cannot be listed is asked again at the next look.
        }

        return [.. passes.Values];
    }

    // Ends the pass of a subscription this instance is delivering: the attempt in flight and every retry after it.
    internal Task CancelAsync(string id)
    {
        lock (running) return running.TryGetValue(id, out var pass) ? pass.CancelAsync() : Task.CompletedTask;
    }

    private async Task PassAsync(string id, CancellationToken stopping)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        lock (running) running[id] = cancel;
        try
        {
            // The claim is declared after the scope, so it is freed before the scope of the store ends.
            await using var scope = services.CreateAsyncScope();
            var pass = scope.ServiceProvider;
            await using var claim = await Store(pass).TryClaimAsync(id, cancel.Token);
            if (claim is not null
                && await Store(pass).FindAsync(id, cancel.Token) is { } subscription && !Ended(subscription))
                await DeliverAsync(pass, subscription, cancel.Token);
        }
        catch (Exception)
        {
            // Whatever a source, a store or the application's code throws, and a cancellation, ends this pass and
            // keeps the position for the next one. Nothing of it is reported: it could hold the secret.
        }
        finally
        {
            lock (running) running.Remove(id);
        }
    }

    private bool Ended(McpWebhookSubscription subscription) => subscription.Expired(Options.TimeProvider.GetUtcNow());

    private async Task DeliverAsync(
        IServiceProvider pass, McpWebhookSubscription subscription, CancellationToken stopping)
    {
        var source = pass.GetRequiredService<IMcpEventSource>();
        var cursor = subscription.Cursor;
        var maxAge = subscription.MaxAgeMs;
        McpEventBatch batch;
        do
        {
            if (Changed(pass, subscription, out _) is { } gone)
            {
                await TerminateAsync(pass, subscription, gone, stopping);
                return;
            }

            batch = await source.ReadAsync(Read(subscription, cursor, maxAge), stopping);
            ArgumentNullException.ThrowIfNull(batch.Cursor);
            if (!await BatchAsync(pass, subscription, batch, cursor, stopping)) return;
            cursor = batch.Cursor;
            maxAge = null;
        }
        while (batch.HasMore && batch.Events.Count > 0);
    }

    // The messages of one read that started at the position `from`, a gap first, and the position after each. False:
    // the subscription has ended, or its position was moved by another, and the pass is over.
    private async Task<bool> BatchAsync(
        IServiceProvider pass, McpWebhookSubscription subscription, McpEventBatch batch, string from,
        CancellationToken stopping)
    {
        if (batch.Truncated && !await MessageAsync(
                pass, subscription, ControlId("gap"),
                McpWebhookMessages.Gap(batch.Events.Count == 0 ? batch.Cursor : from), stopping))
            return false;
        var cursor = from;
        foreach (var occurrence in batch.Events)
        {
            if (!await MessageAsync(
                    pass, subscription, McpWebhookIds.NewWebhookId(random),
                    McpWebhookMessages.Event(subscription.Name, occurrence), stopping)
                || !await MoveAsync(subscription.Id, cursor, occurrence.Cursor, stopping))
                return false;
            cursor = occurrence.Cursor;
        }

        return await MoveAsync(subscription.Id, cursor, batch.Cursor, stopping);
    }

    private McpEventRead Read(McpWebhookSubscription subscription, string cursor, int? maxAge) =>
        new(subscription.Name)
        {
            Arguments = JsonElement.Parse(subscription.Arguments),
            Cursor = cursor,
            MaxAge = maxAge is { } age ? Grown(age, subscription.MaxAgeAskedAt) : null,
            Caller = subscription.Caller,
        };

    // The age limit is of what was young enough when it was asked: it grows by the time passed since, up to
    // EventMaxAgeMsBound, so nothing published after the request is left out. An age over the bound stays as asked.
    private TimeSpan Grown(int askedMs, DateTimeOffset askedAt)
    {
        var age = TimeSpan.FromMilliseconds(askedMs);
        var grown = age + (Options.TimeProvider.GetUtcNow() - askedAt);
        var bound = TimeSpan.FromMilliseconds(Options.EventMaxAgeMsBound);
        return TimeSpan.FromTicks(Math.Max(age.Ticks, Math.Min(grown.Ticks, bound.Ticks)));
    }

    // False: the subscription was removed, or a refresh moved it, during the pass; that position stands.
    private async Task<bool> MoveAsync(string id, string from, string to, CancellationToken stopping)
    {
        if (to == from) return true;
        await using var scope = services.CreateAsyncScope();
        return await Store(scope.ServiceProvider).SaveCursorAsync(id, from, to, stopping);
    }

    // Read in a scope of its own each time: a scoped store may keep what it has read, and would miss a removal or a
    // new secret.
    private async Task<McpWebhookSubscription?> HeldAsync(string id, CancellationToken stopping)
    {
        await using var scope = services.CreateAsyncScope();
        return await Store(scope.ServiceProvider).FindAsync(id, stopping);
    }

    private static McpEventsStreamEnd? Changed(
        IServiceProvider pass, McpWebhookSubscription subscription, out McpEventType current)
    {
        current = McpEventsAccess.Find(pass, subscription.Name)!;
        return McpEventsStreamEnd.Changed(
            current, subscription.InputSchema, subscription.PayloadSchema, McpEventDelivery.Webhook,
            McpEventsStreamEnd.NoWebhook);
    }

    // Before each message the type, its Gate and its Access are asked again. False: the subscription has ended, and the
    // message is not finished.
    private async Task<bool> MessageAsync(
        IServiceProvider pass, McpWebhookSubscription subscription, string webhookId, byte[] body,
        CancellationToken stopping)
    {
        if (Changed(pass, subscription, out var type) is { } gone)
            return await TerminateAsync(pass, subscription, gone, stopping);
        if (!await AdmittedAsync(subscription, type, stopping))
            return await TerminateAsync(pass, subscription, McpEventsStreamEnd.Revoked, stopping);
        return await PostAsync(pass, subscription.Id, webhookId, body, stopping);
    }

    // A scope of its own: there is no request whose services could be asked.
    private async Task<bool> AdmittedAsync(
        McpWebhookSubscription subscription, McpEventType type, CancellationToken stopping)
    {
        await using var scope = services.CreateAsyncScope();
        return await McpRegistryGate.AdmitsAsync(type.Security!, new McpToolInvocation(
            type.Name, scope.ServiceProvider, subscription.Caller, "null",
            JsonElement.Parse(subscription.Arguments), stopping));
    }

    private async Task<bool> TerminateAsync(
        IServiceProvider pass, McpWebhookSubscription subscription, McpEventsStreamEnd end, CancellationToken stopping)
    {
        await PostAsync(pass, subscription.Id, ControlId("terminated"), McpWebhookMessages.Terminated(end), stopping);
        // Only the subscription that was judged: one refreshed since then stays.
        await using var scope = services.CreateAsyncScope();
        await Store(scope.ServiceProvider).RemoveRevisionAsync(subscription.Id, subscription.Revision, stopping);
        return false;
    }

    // Every attempt of a message carries its id and its bytes, with a timestamp and a signature of its own. The
    // subscription is read again before each one: a refresh may have replaced its secret, and one that is removed or
    // expired gets nothing more. False: it is gone.
    private async Task<bool> PostAsync(
        IServiceProvider pass, string id, string webhookId, byte[] body, CancellationToken stopping)
    {
        var options = Options;
        var client = pass.GetRequiredService<IMcpWebhookClient>();
        for (var attempt = 1; ; attempt++)
        {
            if (await HeldAsync(id, stopping) is not { } subscription || Ended(subscription))
                return false;
            var headers = new McpWebhookSigner(subscription.Secret).Sign(
                webhookId, options.TimeProvider.GetUtcNow().ToUnixTimeSeconds(), body, id);
            // The client may be the application's and look at no token: after a cancel nothing is handed to it.
            stopping.ThrowIfCancellationRequested();
            var answer = await McpWebhookAttempt.SendAsync(
                client, new McpWebhookRequest(subscription.Url, headers, body), stopping);
            if (answer is { Outcome: McpWebhookOutcome.Answered, Status: >= 200 and < 300 }) return true;
            // A client may answer a cancelled attempt instead of throwing: the message is not finished, not dropped.
            stopping.ThrowIfCancellationRequested();
            if (answer is { Outcome: McpWebhookOutcome.Answered, Status: 410 or 413 }
                || attempt >= options.WebhookMaxAttempts)
                break;
            await Task.Delay(Backoff(attempt, options.WebhookRetryBaseMs), options.TimeProvider, stopping);
        }

        Interlocked.Increment(ref dropped);
        return true;
    }

    // The base, doubled for each attempt made, and a random part under the base.
    private TimeSpan Backoff(int attempt, int baseMs)
    {
        Span<byte> bytes = stackalloc byte[sizeof(uint)];
        random.Fill(bytes);
        var jitter = BinaryPrimitives.ReadUInt32LittleEndian(bytes) % (uint)baseMs;
        var wait = ((long)baseMs << Math.Min(attempt - 1, MaxDoublings)) + jitter;
        return TimeSpan.FromMilliseconds(Math.Min(wait, int.MaxValue));
    }

    private string ControlId(string type) =>
        McpWebhookIds.Prefix + type + "_" + McpWebhookIds.NewWebhookId(random)[McpWebhookIds.Prefix.Length..];
}
