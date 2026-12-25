using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// Delivery to the webhook subscriptions. The event source has no publish notification, so each subscription is read from
// its saved position every WebhookReadMs, one pass of a subscription at a time: the position is the backlog, and a
// message that is being retried delays its own subscription only. Delivery is at least once.
internal sealed class McpWebhookDelivery(IServiceProvider services, McpRandomSource random)
{
    private const int MaxDoublings = 20;

    private readonly Dictionary<string, Task> passes = new(StringComparer.Ordinal);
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

    private async Task PassAsync(string id, CancellationToken stopping)
    {
        try
        {
            await using var scope = services.CreateAsyncScope();
            var pass = scope.ServiceProvider;
            if (await Store(pass).FindAsync(id, stopping) is { } subscription && !Ended(subscription))
                await DeliverAsync(pass, subscription, stopping);
        }
        catch (Exception)
        {
            // Whatever a source, a store or the application's code throws ends this pass and keeps the position for
            // the next one. Nothing of it is reported: it could hold the secret.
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
            if (batch.Truncated && !await MessageAsync(
                    pass, subscription, ControlId("gap"),
                    McpWebhookMessages.Gap(batch.Events.Count == 0 ? batch.Cursor : cursor), stopping))
                return;
            foreach (var occurrence in batch.Events)
            {
                if (Ended(subscription) || !await MessageAsync(
                        pass, subscription, McpWebhookIds.NewWebhookId(random),
                        McpWebhookMessages.Event(subscription.Name, occurrence), stopping))
                    return;
                cursor = await MoveAsync(pass, subscription.Id, cursor, occurrence.Cursor, stopping);
            }

            cursor = await MoveAsync(pass, subscription.Id, cursor, batch.Cursor, stopping);
            maxAge = null;
        }
        while (batch.HasMore && batch.Events.Count > 0);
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

    private static async Task<string> MoveAsync(
        IServiceProvider pass, string id, string from, string to, CancellationToken stopping)
    {
        if (to != from) await Store(pass).SaveCursorAsync(id, to, stopping);
        return to;
    }

    private static McpEventsStreamEnd? Changed(
        IServiceProvider pass, McpWebhookSubscription subscription, out McpEventType current)
    {
        current = McpEventsAccess.Find(pass, subscription.Name)!;
        return McpEventsStreamEnd.Changed(
            current, subscription.InputSchema, subscription.PayloadSchema, McpEventDelivery.Webhook,
            McpEventsStreamEnd.NoWebhook);
    }

    // Before each message the type, its Gate and its Access are asked again. False: the subscription has ended.
    private async Task<bool> MessageAsync(
        IServiceProvider pass, McpWebhookSubscription subscription, string webhookId, byte[] body,
        CancellationToken stopping)
    {
        if (Changed(pass, subscription, out var type) is { } gone)
            return await TerminateAsync(pass, subscription, gone, stopping);
        if (!await AdmittedAsync(subscription, type, stopping))
            return await TerminateAsync(pass, subscription, McpEventsStreamEnd.Revoked, stopping);
        await PostAsync(pass, subscription, webhookId, body, stopping);
        return true;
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
        await PostAsync(pass, subscription, ControlId("terminated"), McpWebhookMessages.Terminated(end), stopping);
        await Store(pass).RemoveAsync(subscription.Id, stopping);
        return false;
    }

    // Every attempt of a message carries its id and its bytes, with a timestamp and a signature of its own.
    private async Task PostAsync(
        IServiceProvider pass, McpWebhookSubscription subscription, string webhookId, byte[] body,
        CancellationToken stopping)
    {
        var options = Options;
        var client = pass.GetRequiredService<IMcpWebhookClient>();
        var signer = new McpWebhookSigner(subscription.Secret);
        for (var attempt = 1; ; attempt++)
        {
            var headers = signer.Sign(
                webhookId, options.TimeProvider.GetUtcNow().ToUnixTimeSeconds(), body, subscription.Id);
            var answer = await McpWebhookAttempt.SendAsync(
                client, new McpWebhookRequest(subscription.Url, headers, Again(body)), stopping);
            if (answer is { Outcome: McpWebhookOutcome.Answered, Status: >= 200 and < 300 }) return;
            // A client may answer a cancelled attempt instead of throwing: the message is not finished, not dropped.
            stopping.ThrowIfCancellationRequested();
            if (answer is { Status: 410 }) await Store(pass).RemoveAsync(subscription.Id, stopping);
            if (answer is { Outcome: McpWebhookOutcome.Answered, Status: 410 or 413 }
                || attempt >= 100)
                break;
            await Task.Delay(Backoff(attempt, options.WebhookRetryBaseMs), options.TimeProvider, stopping);
        }

        Interlocked.Increment(ref dropped);
    }

    private static byte[] Again(byte[] body)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            JsonElement.Parse(body).WriteTo(writer);
        return stream.ToArray();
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
