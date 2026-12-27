namespace Neemle.ApiLite;

/// <summary>One verified webhook subscription.</summary>
/// <param name="Id">Derived from the principal, the URL, the event name and the arguments.</param>
/// <param name="Caller">Who subscribed.</param>
/// <param name="Name">The event type.</param>
/// <param name="Arguments">The subscription arguments as canonical JSON.</param>
/// <param name="Url">The https callback URL.</param>
/// <param name="Secret">The client's whsec_ secret; a store guards it as a credential.</param>
/// <param name="Cursor">The position of the next occurrence to deliver.</param>
public sealed record McpWebhookSubscription(
    string Id, McpCaller Caller, string Name, string Arguments, Uri Url, string Secret, string Cursor)
{
    /// <summary>A new one at each subscribe and refresh, never at a move of the position. A store keeps it.</summary>
    public string Revision { get; init; } = "";

    /// <summary>The input schema of the event type at subscribe; a changed one ends the subscription.</summary>
    public string InputSchema { get; init; } = "";

    /// <summary>The payload schema of the event type at subscribe; a changed one ends the subscription.</summary>
    public string PayloadSchema { get; init; } = "";

    /// <summary>The age limit the subscription asked for.</summary>
    public int? MaxAgeMs { get; init; }

    /// <summary>When that limit was asked; a later replay allows for the time passed since. A store keeps both.</summary>
    public DateTimeOffset MaxAgeAskedAt { get; init; }

    /// <summary>When the subscription ends unless it is refreshed; null: it does not expire.</summary>
    public DateTimeOffset? RefreshBefore { get; init; }

    internal bool Expired(DateTimeOffset now) => RefreshBefore <= now;

    // The record's own text would hold the secret.
    public override string ToString() => nameof(McpWebhookSubscription) + " " + Id;
}
