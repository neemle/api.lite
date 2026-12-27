namespace Neemle.ApiLite;

/// <summary>
/// Where webhook subscriptions are kept. A host replaces it; the default holds them in this instance only. A stored
/// subscription is one whose endpoint was verified.
/// </summary>
/// <remarks>
/// The library never removes a subscription because it expired: removing expired records is the store's own task, at a
/// time of its choosing. The built-in store does it when it lists the active ones.
/// </remarks>
public interface IMcpWebhookStore
{
    /// <summary>
    /// True when a stored subscription, and so its verification, survives a restart. Only such a store is granted a
    /// subscription without expiry.
    /// </summary>
    bool IsDurable { get; }

    /// <summary>
    /// The subscription of that id, or null. An expired one may be returned: the library takes it for absent, so a
    /// store need not filter it.
    /// </summary>
    ValueTask<McpWebhookSubscription?> FindAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Adds the subscription, or replaces the one of the same id.</summary>
    ValueTask SaveAsync(McpWebhookSubscription subscription, CancellationToken cancellationToken = default);

    ValueTask RemoveAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>The subscriptions that have not expired at <paramref name="now"/>.</summary>
    ValueTask<IReadOnlyList<McpWebhookSubscription>> ListActiveAsync(
        DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves the position of the subscription of that id from <paramref name="expected"/> to
    /// <paramref name="cursor"/>, in one step: false, and nothing is written, when it is gone or its position is no
    /// longer the expected one, as after a refresh. The age limit is of the replay from the position asked for, so a
    /// moved subscription no longer has one.
    /// </summary>
    ValueTask<bool> SaveCursorAsync(
        string id, string expected, string cursor, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the subscription of that id only while its Revision is <paramref name="revision"/>, in one step: false,
    /// and nothing is removed, when it is gone or was refreshed since. Delivery ends a subscription with this;
    /// events/unsubscribe removes by id, with <see cref="RemoveAsync"/>.
    /// </summary>
    ValueTask<bool> RemoveRevisionAsync(string id, string revision, CancellationToken cancellationToken = default);

    /// <summary>
    /// Claims a subscription for one delivering owner: null while another holds it. Disposing the claim frees it. The
    /// claim is on the id, not on a record: the id need not name a stored subscription, and a claim stays held when the
    /// subscription of that id is removed or replaced.
    /// </summary>
    ValueTask<IAsyncDisposable?> TryClaimAsync(string id, CancellationToken cancellationToken = default);
}
