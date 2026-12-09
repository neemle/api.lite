using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Neemle.ApiLite;

internal sealed class McpWebhookSigner
{
    internal const string SecretPrefix = "whsec_";
    internal const int MinKeyBytes = 24;
    internal const int MaxKeyBytes = 64;
    internal const string IdHeader = "webhook-id";
    internal const string TimestampHeader = "webhook-timestamp";
    internal const string SignatureHeader = "webhook-signature";
    internal const string SubscriptionHeader = "X-MCP-Subscription-Id";
    internal const string SignaturePrefix = "v1,";

    private readonly byte[] key;

    internal McpWebhookSigner(string secret)
    {
        key = DecodeKey(secret);
    }

    internal IReadOnlyList<KeyValuePair<string, string>> Sign(
        string webhookId, long timestamp, ReadOnlySpan<byte> body, string subscriptionId)
    {
        ArgumentNullException.ThrowIfNull(webhookId);
        ArgumentNullException.ThrowIfNull(subscriptionId);
        var stamp = timestamp.ToString(CultureInfo.InvariantCulture);
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        mac.AppendData(Encoding.UTF8.GetBytes(webhookId + "." + stamp + "."));
        mac.AppendData(body);
        var signature = SignaturePrefix + Convert.ToBase64String(mac.GetHashAndReset());
        return
        [
            new(IdHeader, webhookId),
            new(TimestampHeader, stamp),
            new(SignatureHeader, signature),
            new(SubscriptionHeader, subscriptionId),
        ];
    }

    public override string ToString() => nameof(McpWebhookSigner);

    private static byte[] DecodeKey(string secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        if (!secret.StartsWith(SecretPrefix, StringComparison.Ordinal)) throw Refusal();
        var text = secret.AsSpan(SecretPrefix.Length);
        Span<byte> buffer = stackalloc byte[MaxKeyBytes];
        if (!Convert.TryFromBase64Chars(text, buffer, out var written) || written < MinKeyBytes) throw Refusal();
        var decoded = buffer[..written].ToArray();
        CryptographicOperations.ZeroMemory(buffer);
        if (!text.SequenceEqual(Convert.ToBase64String(decoded))) throw Refusal();
        return decoded;
    }

    private static ArgumentException Refusal() =>
        new("The webhook secret must be whsec_ followed by the standard base64 of 24 to 64 bytes.", "secret");
}
