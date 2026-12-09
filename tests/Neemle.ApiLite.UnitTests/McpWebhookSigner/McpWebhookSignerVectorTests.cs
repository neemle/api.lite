using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class McpWebhookSignerVectorTests
{
    private static string SignatureOf(string secret, string id, long timestamp, byte[] body) =>
        new McpWebhookSigner(secret).Sign(id, timestamp, body, WebhookVectors.SubscriptionId)
            .Single(h => h.Key == "webhook-signature").Value;

    [Fact(DisplayName = "[SEC][UC-045] APIL-162 AC1 the binary-key secret decodes to the recorded 24 bytes, which hold "
        + "0x80..0xFF "
        + "and are not valid UTF-8 text, and the recorded command names that key")]
    public void The_vector_key_is_binary()
    {
        var key = Convert.FromBase64String(WebhookVectors.BinarySecret["whsec_".Length..]);

        Assert.Equal(Convert.FromHexString(WebhookVectors.HexKey), key);
        Assert.Equal(24, key.Length);
        Assert.Contains(key, b => b >= 0x80);
        Assert.Throws<DecoderFallbackException>(() => new UTF8Encoding(false, true).GetString(key));
        Assert.Contains("hexkey:" + WebhookVectors.HexKey + " -binary | base64", WebhookVectors.OpensslCommand);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-162 AC1 the signature of the binary-key vector equals the literal computed "
        + "by openssl")]
    public void Binary_key_vector_equals_the_openssl_literal()
    {
        var signature = SignatureOf(
            WebhookVectors.BinarySecret, WebhookVectors.Id, WebhookVectors.Timestamp,
            WebhookVectors.Ascii(WebhookVectors.AsciiBody));

        Assert.Equal(WebhookVectors.AsciiSignature, signature);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-162 AC1 the published Standard Webhooks library vector (python "
        + "tests/test_webhooks.py) "
        + "is signed to its literal, which openssl reproduces")]
    public void Published_vector_equals_its_literal()
    {
        var signature = SignatureOf(
            WebhookVectors.PublishedSecret, WebhookVectors.PublishedId, WebhookVectors.PublishedTimestamp,
            WebhookVectors.Ascii(WebhookVectors.PublishedBody));

        Assert.Equal(WebhookVectors.PublishedSignature, signature);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-162 AC3 a body with non-ASCII text and a newline is signed over its exact "
        + "UTF-8 bytes")]
    public void Non_ascii_body_with_a_newline_is_signed_as_given()
    {
        var signature = SignatureOf(
            WebhookVectors.BinarySecret, WebhookVectors.Id, WebhookVectors.Timestamp,
            WebhookVectors.NonAsciiNewlineBody);

        Assert.Equal(WebhookVectors.NonAsciiNewlineSignature, signature);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-162 AC3 bytes that are not valid UTF-8 are signed as given, never "
        + "re-encoded")]
    public void A_body_that_is_not_utf8_is_signed_as_given()
    {
        var signature = SignatureOf(
            WebhookVectors.BinarySecret, WebhookVectors.Id, WebhookVectors.Timestamp, WebhookVectors.NonUtf8Body);

        Assert.Equal(WebhookVectors.NonUtf8Signature, signature);
    }
}
