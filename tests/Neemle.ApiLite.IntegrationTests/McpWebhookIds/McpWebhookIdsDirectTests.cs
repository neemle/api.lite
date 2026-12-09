using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class McpWebhookIdsDirectTests
{
    private const string Secret = "whsec_gP9/AMMoip4PHi08S1ppeIeWpbTD0uHw";
    private const string Id = "msg_2KWPBgLlAfxdpx2AI54pPJ85f4W";
    private const long Stamp = 1674087231;
    private const string Body =
        "{\"type\":\"contact.created\",\"data\":{\"id\":\"1f81eb52-5198-4599-803e-771906343485\"}}";
    private const string Signature = "v1,feYiphtTWRW+HdKOGF5SnLYF8w3w/1FUOM1BPBlNrgk=";
    private const long N = McpWebhookVerifier.ToleranceSeconds;

    private static readonly byte[] BodyBytes = Encoding.ASCII.GetBytes(Body);

    private sealed class Pattern(byte[] bytes) : McpRandomSource
    {
        internal int Requested { get; private set; }

        internal override void Fill(Span<byte> destination)
        {
            Requested = destination.Length;
            bytes.CopyTo(destination);
        }
    }

    private static ManualTimeProvider ClockAt(long unixSeconds) =>
        new(DateTimeOffset.FromUnixTimeSeconds(unixSeconds));

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC1 AC2 a directly instantiated generator turns 16 bytes of the "
        + "injected source into the golden id and refuses a missing source")]
    public void The_generator_encodes_the_injected_bytes()
    {
        var source = new Pattern(Convert.FromHexString("fbfbfbfbfbfbfbfbfbfbfbfbfbfbfbfb"));

        var id = McpWebhookIds.NewWebhookId(source);

        Assert.Equal("msg_-_v7-_v7-_v7-_v7-_v7-w", id);
        Assert.Equal(16, source.Requested);
        Assert.Matches("^[A-Za-z0-9_-]+$", id);
        Assert.Throws<ArgumentNullException>(() => McpWebhookIds.NewWebhookId(null!));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC2 the default source fills 16 bytes and two reads differ, and its "
        + "ids are header-safe")]
    public void The_default_source_is_the_cryptographic_one()
    {
        var first = new byte[16];
        var second = new byte[16];

        McpRandomSource.Default.Fill(first);
        McpRandomSource.Default.Fill(second);

        Assert.NotEqual(first, second);
        Assert.Matches("^msg_[A-Za-z0-9_-]{22}$", McpWebhookIds.NewWebhookId(McpRandomSource.Default));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC3 a directly instantiated verifier accepts the openssl-derived "
        + "signature and refuses a flipped bit, a short one, a null and an empty one")]
    public void The_verifier_accepts_only_the_right_signature()
    {
        var signer = new McpWebhookSigner(Secret);
        var time = ClockAt(Stamp);
        var mac = Convert.FromBase64String(Signature["v1,".Length..]);
        mac[0] ^= 1;

        bool Verify(string? signature) =>
            McpWebhookVerifier.Verify(signer, Id, Stamp, BodyBytes, signature, time);

        Assert.True(Verify(Signature));
        Assert.False(Verify("v1," + Convert.ToBase64String(mac)));
        Assert.False(Verify(Signature[..^1]));
        Assert.False(Verify(null));
        Assert.False(Verify(string.Empty));
        Assert.False(McpWebhookVerifier.SignatureMatches(string.Empty, Signature));
        Assert.False(McpWebhookVerifier.SignatureMatches(null, Signature));
        Assert.Throws<ArgumentNullException>(
            () => McpWebhookVerifier.Verify(null!, Id, Stamp, BodyBytes, Signature, time));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC4 a timestamp N seconds old or ahead is accepted and N+1 refused, "
        + "and a right signature outside the tolerance is refused")]
    public void The_tolerance_boundaries_are_exact()
    {
        var time = ClockAt(Stamp);
        var signer = new McpWebhookSigner(Secret);

        Assert.True(McpWebhookVerifier.WithinTolerance(Stamp - N, time));
        Assert.False(McpWebhookVerifier.WithinTolerance(Stamp - N - 1, time));
        Assert.True(McpWebhookVerifier.WithinTolerance(Stamp + N, time));
        Assert.False(McpWebhookVerifier.WithinTolerance(Stamp + N + 1, time));
        Assert.Throws<ArgumentNullException>(() => McpWebhookVerifier.WithinTolerance(Stamp, null!));
        time.Advance(TimeSpan.FromSeconds(N + 1));
        Assert.False(McpWebhookVerifier.Verify(signer, Id, Stamp, BodyBytes, Signature, time));
    }
}
