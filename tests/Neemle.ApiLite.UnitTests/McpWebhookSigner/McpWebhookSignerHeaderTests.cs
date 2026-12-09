using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class McpWebhookSignerHeaderTests
{
    private static readonly McpWebhookSigner Signer = new(WebhookVectors.BinarySecret);
    private static readonly byte[] Body = WebhookVectors.Ascii(WebhookVectors.AsciiBody);

    private static IReadOnlyList<KeyValuePair<string, string>> Sign(long timestamp) =>
        Signer.Sign(WebhookVectors.Id, timestamp, Body, WebhookVectors.SubscriptionId);

    [Fact(DisplayName = "[APIL-162] AC3 the signer returns exactly the four headers, in order, with the stated values")]
    public void Exactly_four_headers()
    {
        var headers = Sign(WebhookVectors.Timestamp);

        Assert.Equal(
            new[] { "webhook-id", "webhook-timestamp", "webhook-signature", "X-MCP-Subscription-Id" },
            headers.Select(h => h.Key));
        Assert.Equal(WebhookVectors.Id, headers[0].Value);
        Assert.Equal("1674087231", headers[1].Value);
        Assert.Equal(WebhookVectors.SubscriptionId, headers[3].Value);
    }

    [Fact(DisplayName = "[APIL-162] AC3 the signature header is v1, followed by standard base64 of 32 bytes with "
        + "padding")]
    public void The_signature_has_the_v1_prefix_and_standard_base64()
    {
        var signature = Sign(WebhookVectors.Timestamp)[2].Value;

        Assert.Matches(new Regex("^v1,[A-Za-z0-9+/]{43}=$"), signature);
        Assert.Equal(32, Convert.FromBase64String(signature["v1,".Length..]).Length);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-162 AC2 the same id signed with two timestamps gives two different "
        + "signatures")]
    public void Two_timestamps_give_two_signatures()
    {
        var first = Sign(WebhookVectors.Timestamp)[2].Value;
        var second = Sign(WebhookVectors.Timestamp + 1)[2].Value;

        Assert.NotEqual(first, second);
        Assert.Equal(WebhookVectors.AsciiNextSecondSignature, second);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-162 AC2 the same id, timestamp and body signed twice give the same "
        + "signature, "
        + "and the id is the caller's, returned as given")]
    public void The_same_input_twice_gives_the_same_signature()
    {
        var first = Sign(WebhookVectors.Timestamp);
        var second = Signer.Sign(WebhookVectors.Id, WebhookVectors.Timestamp, Body, "sub_other");

        Assert.Equal(first[2].Value, second[2].Value);
        Assert.Equal(first[0].Value, second[0].Value);
    }

    [Fact(DisplayName = "[APIL-162] AC3 a missing webhook id or subscription id is an ArgumentNullException")]
    public void Missing_ids_are_refused()
    {
        Assert.Throws<ArgumentNullException>(() => Signer.Sign(null!, 1, Body, WebhookVectors.SubscriptionId));
        Assert.Throws<ArgumentNullException>(() => Signer.Sign(WebhookVectors.Id, 1, Body, null!));
    }
}
