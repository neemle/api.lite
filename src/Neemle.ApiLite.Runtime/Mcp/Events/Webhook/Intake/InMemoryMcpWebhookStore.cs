namespace Neemle.ApiLite;

internal sealed class InMemoryMcpWebhookStore : IMcpWebhookStore
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, McpWebhookSubscription> held = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Claim> claims = new(StringComparer.Ordinal);

    public bool IsDurable => false;

    public ValueTask<McpWebhookSubscription?> FindAsync(string id, CancellationToken cancellationToken = default)
    {
        lock (gate) return ValueTask.FromResult(held.GetValueOrDefault(id));
    }

    public ValueTask SaveAsync(McpWebhookSubscription subscription, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        lock (gate) held[subscription.Id] = subscription;
        return ValueTask.CompletedTask;
    }

    public ValueTask RemoveAsync(string id, CancellationToken cancellationToken = default)
    {
        lock (gate) held.Remove(id);
        return ValueTask.CompletedTask;
    }

    public ValueTask<IReadOnlyList<McpWebhookSubscription>> ListActiveAsync(
        DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            foreach (var gone in held.Values.Where(x => x.Expired(now)).ToArray()) held.Remove(gone.Id);
            return ValueTask.FromResult<IReadOnlyList<McpWebhookSubscription>>(held.Values.ToArray());
        }
    }

    public ValueTask<bool> SaveCursorAsync(
        string id, string expected, string cursor, CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            if (!held.TryGetValue(id, out var found) || found.Cursor != expected) return ValueTask.FromResult(false);
            held[id] = found with { Cursor = cursor, MaxAgeMs = null };
            return ValueTask.FromResult(true);
        }
    }

    public ValueTask<bool> RemoveRevisionAsync(
        string id, string revision, CancellationToken cancellationToken = default)
    {
        lock (gate)
            return ValueTask.FromResult(
                held.TryGetValue(id, out var found) && found.Revision == revision && held.Remove(id));
    }

    public ValueTask<IAsyncDisposable?> TryClaimAsync(string id, CancellationToken cancellationToken = default)
    {
        var claim = new Claim(this, id);
        lock (gate) return ValueTask.FromResult<IAsyncDisposable?>(claims.TryAdd(id, claim) ? claim : null);
    }

    // Only the claim that holds the id frees it, so disposing one twice leaves a later claim standing.
    private void Release(string id, Claim claim)
    {
        lock (gate)
            ((ICollection<KeyValuePair<string, Claim>>)claims).Remove(new KeyValuePair<string, Claim>(id, claim));
    }

    private sealed class Claim(InMemoryMcpWebhookStore store, string id) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            store.Release(id, this);
            return ValueTask.CompletedTask;
        }
    }
}
