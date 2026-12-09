using System.Security.Cryptography;
using System.Text;

namespace Neemle.ApiLite;

internal static class McpWebhookVerifier
{
    internal const long ToleranceSeconds = 300;

    internal static bool SignatureMatches(string? expected, string? actual)
    {
        if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(actual)) return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual));
    }

    internal static bool WithinTolerance(long timestamp, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        var now = time.GetUtcNow().ToUnixTimeSeconds();
        return timestamp >= now - ToleranceSeconds && timestamp <= now + ToleranceSeconds;
    }

    internal static bool Verify(
        McpWebhookSigner signer, string webhookId, long timestamp, ReadOnlySpan<byte> body, string? signature,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(signer);
        if (!WithinTolerance(timestamp, time)) return false;
        var headers = signer.Sign(webhookId, timestamp, body, string.Empty);
        return SignatureMatches(headers.Single(h => h.Key is McpWebhookSigner.SignatureHeader).Value, signature);
    }
}
