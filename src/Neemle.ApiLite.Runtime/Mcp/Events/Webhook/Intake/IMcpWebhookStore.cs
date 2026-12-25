namespace Neemle.ApiLite;

/// <summary>
/// Where webhook subscriptions are kept. A host replaces it; the default holds them in this instance only. A stored
/// subscription is one whose endpoint was verified.
/// </summary>
public interface IMcpWebhookStore
{
    /// <summary>
    /// True when a stored subscription, and so its verification, survives a restart. Only such a store is granted a
    /// subscription without expiry.
    /// </summary>
    bool IsDurable { get; }

    ValueTask<McpWebhookSubscription?> FindAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Adds the subscription, or replaces the one of the same id.</summary>
    ValueTask SaveAsync(McpWebhookSubscription subscription, CancellationToken cancellationToken = default);

    ValueTask RemoveAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>The subscriptions that have not expired at <paramref name="now"/>.</summary>
    ValueTask<IReadOnlyList<McpWebhookSubscription>> ListActiveAsync(
        DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves the position of a subscription; nothing happens when it is gone. The age limit is of the replay from the
    /// position asked for, so a moved subscription no longer has one.
    /// </summary>
    ValueTask SaveCursorAsync(string id, string cursor, CancellationToken cancellationToken = default);

    /// <summary>
    /// Claims a subscription for one delivering owner: null while another holds it. Disposing the claim frees it.
    /// </summary>
    ValueTask<IAsyncDisposable?> TryClaimAsync(string id, CancellationToken cancellationToken = default);
}
