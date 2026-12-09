using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class McpWebhookSignerDirectTests
{
    private const string BinarySecret = "whsec_gP9/AMMoip4PHi08S1ppeIeWpbTD0uHw";
    private const string Id = "msg_2KWPBgLlAfxdpx2AI54pPJ85f4W";
    private const string Body =
        "{\"type\":\"contact.created\",\"data\":{\"id\":\"1f81eb52-5198-4599-803e-771906343485\"}}";
    private const string PublishedSecret = "whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw";
    private static readonly byte[] NonUtf8Body = [0x7b, 0x22, 0xff, 0xfe, 0x80, 0x22, 0x7d];

    private static IReadOnlyList<KeyValuePair<string, string>> Headers(
        string secret, string id, long stamp, byte[] body) =>
        new McpWebhookSigner(secret).Sign(id, stamp, body, "sub_0123456789abcdef");

    [Fact(DisplayName = "[SEC][UC-045] APIL-162 AC1 a directly instantiated signer signs the binary-key vector to the "
        + "openssl literal "
        + "under exactly the four headers")]
    public void The_binary_key_vector_is_signed_to_the_literal()
    {
        var headers = Headers(BinarySecret, Id, 1674087231, System.Text.Encoding.ASCII.GetBytes(Body));

        Assert.Equal(
            new[] { "webhook-id", "webhook-timestamp", "webhook-signature", "X-MCP-Subscription-Id" },
            headers.Select(h => h.Key));
        Assert.Equal("v1,feYiphtTWRW+HdKOGF5SnLYF8w3w/1FUOM1BPBlNrgk=", headers[2].Value);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-162 AC1 AC3 the published vector and a non-UTF-8 body are signed to "
        + "their literals")]
    public void The_published_vector_and_a_non_utf8_body_are_signed_to_their_literals()
    {
        var published = Headers(
            PublishedSecret, "msg_p5jXN8AQM9LWM0D4loKWxJek", 1614265330,
            System.Text.Encoding.ASCII.GetBytes("{\"test\": 2432232314}"));
        var raw = Headers(BinarySecret, Id, 1674087231, NonUtf8Body);

        Assert.Equal("v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=", published[2].Value);
        Assert.Equal("v1,dws/3X4jIEoQ7v2WyMHKQ3TWD6d4SElUz6612CRQWo8=", raw[2].Value);
    }

    public static TheoryData<string> Refused => new()
    {
        Convert.ToBase64String(new byte[24]),
        "whsec_",
        "whsec_not-base64-at-all!!",
        "whsec_" + Convert.ToBase64String(new byte[24]).Insert(8, " "),
        "whsec_" + Convert.ToBase64String(new byte[23]),
        "whsec_" + Convert.ToBase64String(new byte[65]),
    };

    [Theory(DisplayName = "[SEC][UC-045] APIL-162 AC4 AC5 a secret that is not whsec_ and 24..64 bytes is refused "
        + ""
        + "without a part of it in the text")]
    [MemberData(nameof(Refused))]
    public void An_invalid_secret_is_refused_and_stays_out_of_the_text(string secret)
    {
        var thrown = Assert.Throws<ArgumentException>(() => new McpWebhookSigner(secret));

        var rest = secret.StartsWith("whsec_", StringComparison.Ordinal) ? secret["whsec_".Length..] : secret;
        Assert.True(rest.Length == 0 || !thrown.ToString().Contains(rest, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "[APIL-162] AC4 24 and 64 key bytes are accepted, nulls are refused, ToString "
        + "names the type only")]
    public void The_bounds_are_accepted_and_nulls_are_refused()
    {
        Assert.Equal(4, Headers("whsec_" + Convert.ToBase64String(new byte[24]), Id, 1, [1]).Count);
        Assert.Equal(4, Headers("whsec_" + Convert.ToBase64String(new byte[64]), Id, 1, [1]).Count);
        Assert.Throws<ArgumentNullException>(() => new McpWebhookSigner(null!));
        Assert.Throws<ArgumentNullException>(() => Headers(BinarySecret, null!, 1, [1]));
        Assert.Equal(nameof(McpWebhookSigner), new McpWebhookSigner(BinarySecret).ToString());
    }
}
