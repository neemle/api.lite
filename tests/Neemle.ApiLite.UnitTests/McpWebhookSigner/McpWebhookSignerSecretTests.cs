using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class McpWebhookSignerSecretTests
{
    private const string Sentinel = "SENTINEL-4f9c1d7a2b-secret-text";

    public static TheoryData<string, string> Refused => new()
    {
        { "no prefix", Convert.ToBase64String(new byte[24]) },
        { "wrong prefix", "whsek_" + Convert.ToBase64String(new byte[24]) },
        { "prefix only", "whsec_" },
        { "not base64", "whsec_" + Sentinel + "!!" },
        { "url-safe alphabet", "whsec_" + new string('_', 32) },
        { "whitespace inside", "whsec_" + Convert.ToBase64String(new byte[24]).Insert(8, " ") },
        { "23 bytes", WebhookVectors.SecretOf(23) },
        { "65 bytes", WebhookVectors.SecretOf(65) },
    };

    private static string[] ThrownTexts(string secret)
    {
        var thrown = Assert.Throws<ArgumentException>(() => new McpWebhookSigner(secret));
        return [thrown.Message, thrown.ToString()];
    }

    private static bool SharesAWindow(string text, string secret)
    {
        for (var at = 0; at + 8 <= secret.Length; at++)
            if (text.Contains(secret.Substring(at, 8), StringComparison.Ordinal)) return true;
        return false;
    }

    [Theory(DisplayName = "[SEC][UC-045] APIL-162 AC4 a secret without the prefix, with non-base64 text or not 24..64 "
        + "bytes is refused")]
    [MemberData(nameof(Refused))]
    public void Invalid_secrets_are_refused(string kind, string secret)
    {
        Assert.NotEmpty(kind);

        Assert.Throws<ArgumentException>(() => new McpWebhookSigner(secret));
    }

    [Theory(DisplayName = "[APIL-162] AC4 24 and 64 key bytes are accepted")]
    [InlineData(24)]
    [InlineData(64)]
    public void The_bounds_are_accepted(int keyBytes)
    {
        var signer = new McpWebhookSigner(WebhookVectors.SecretOf(keyBytes));

        Assert.Equal(4, signer.Sign("id", 1, [1], "sub").Count);
    }

    [Fact(DisplayName = "[APIL-162] AC4 a null secret is an ArgumentNullException")]
    public void A_null_secret_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => new McpWebhookSigner(null!));
    }

    [Theory(DisplayName = "[SEC][UC-045] APIL-162 AC4 AC5 the refusal text contains no part of the secret")]
    [MemberData(nameof(Refused))]
    public void The_refusal_names_no_part_of_the_secret(string kind, string secret)
    {
        Assert.NotEmpty(kind);

        foreach (var text in ThrownTexts(secret))
            Assert.False(SharesAWindow(text, secret), text);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-162 AC5 a sentinel secret is in no exception message, string or ToString "
        + "the signer produces")]
    public void A_sentinel_secret_never_surfaces()
    {
        var secret = "whsec_" + Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes(Sentinel[..24]));
        var signer = new McpWebhookSigner(secret);
        var thrown = Assert.Throws<ArgumentNullException>(() => signer.Sign(null!, 1, [1], "sub"));
        var texts = new[] { signer.ToString(), thrown.Message, thrown.ToString() };
        var headers = signer.Sign("id", 1, [1], "sub").Select(h => h.Value);

        foreach (var text in texts.Concat(headers))
            Assert.False(SharesAWindow(text, secret) || SharesAWindow(text, Sentinel), text);
    }
}
