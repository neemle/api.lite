namespace Neemle.ApiLite;

public sealed class PatIdentity
{
    public PatIdentity(string subject, string tokenId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenId);
        Subject = subject;
        TokenId = tokenId;
    }

    public string Subject { get; }

    public string TokenId { get; }

    public IReadOnlyList<string> Scopes { get; init; } = [];

    public DateTimeOffset? ExpiresAt { get; init; }
}
