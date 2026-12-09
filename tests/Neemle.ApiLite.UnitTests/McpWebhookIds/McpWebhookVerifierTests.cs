using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class McpWebhookVerifierTests
{
    private const long N = McpWebhookVerifier.ToleranceSeconds;

    private static readonly McpWebhookSigner Signer = new(WebhookVectors.BinarySecret);
    private static readonly byte[] Body = WebhookVectors.Ascii(WebhookVectors.AsciiBody);

    private static ManualTimeProvider ClockAt(long unixSeconds) =>
        new(DateTimeOffset.FromUnixTimeSeconds(unixSeconds));

    private static bool Verify(string? signature, ManualTimeProvider? time = null, long? timestamp = null) =>
        McpWebhookVerifier.Verify(
            Signer, WebhookVectors.Id, timestamp ?? WebhookVectors.Timestamp, Body, signature,
            time ?? ClockAt(WebhookVectors.Timestamp));

    private static string WithBitFlipped(int bit)
    {
        var mac = Convert.FromBase64String(WebhookVectors.AsciiSignature["v1,".Length..]);
        mac[bit / 8] ^= (byte)(1 << (bit % 8));
        return "v1," + Convert.ToBase64String(mac);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC3 the verification helper accepts the openssl-derived signature of "
        + "the binary-key vector")]
    public void The_right_signature_is_accepted()
    {
        Assert.True(Verify(WebhookVectors.AsciiSignature));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC3 each of the 256 one-bit-flipped signatures is refused")]
    public void A_one_bit_flipped_signature_is_refused()
    {
        var accepted = Enumerable.Range(0, 256).Where(bit => Verify(WithBitFlipped(bit))).ToArray();

        Assert.Empty(accepted);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC3 a signature one character short or one long is refused")]
    public void A_wrong_length_signature_is_refused()
    {
        var signature = WebhookVectors.AsciiSignature;

        Assert.False(Verify(signature[..^1]));
        Assert.False(Verify(signature + "A"));
        Assert.False(Verify("v1,"));
        Assert.False(Verify(signature["v1,".Length..]));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC3 a null and an empty signature are refused")]
    public void A_null_and_an_empty_signature_are_refused()
    {
        Assert.False(Verify(null));
        Assert.False(Verify(string.Empty));
        Assert.False(McpWebhookVerifier.SignatureMatches(null, null));
        Assert.False(McpWebhookVerifier.SignatureMatches(string.Empty, string.Empty));
        Assert.False(McpWebhookVerifier.SignatureMatches(WebhookVectors.AsciiSignature, null));
        Assert.False(McpWebhookVerifier.SignatureMatches(null, WebhookVectors.AsciiSignature));
        Assert.True(McpWebhookVerifier.SignatureMatches(WebhookVectors.AsciiSignature, WebhookVectors.AsciiSignature));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC3 the signature of another id, timestamp or body is refused")]
    public void A_signature_of_other_fields_is_refused()
    {
        var time = ClockAt(WebhookVectors.Timestamp);

        Assert.False(McpWebhookVerifier.Verify(
            Signer, "msg_other", WebhookVectors.Timestamp, Body, WebhookVectors.AsciiSignature, time));
        Assert.False(Verify(WebhookVectors.AsciiSignature, time, WebhookVectors.Timestamp + 1));
        Assert.False(McpWebhookVerifier.Verify(
            Signer, WebhookVectors.Id, WebhookVectors.Timestamp, [.. Body, 0x20], WebhookVectors.AsciiSignature, time));
        Assert.True(Verify(WebhookVectors.AsciiNextSecondSignature, time, WebhookVectors.Timestamp + 1));
    }

    [Theory(DisplayName = "[SEC][UC-045] APIL-176 AC4 a timestamp N seconds old or ahead is accepted and N+1 refused")]
    [InlineData(0, true)]
    [InlineData(-N, true)]
    [InlineData(-N - 1, false)]
    [InlineData(N, true)]
    [InlineData(N + 1, false)]
    public void The_tolerance_boundary_is_exact(long offset, bool accepted)
    {
        var time = ClockAt(WebhookVectors.Timestamp);

        Assert.Equal(accepted, McpWebhookVerifier.WithinTolerance(WebhookVectors.Timestamp + offset, time));
    }

    [Fact(DisplayName = "[APIL-176] AC4 the tolerance is 300 seconds and the clock is the injected provider")]
    public void The_tolerance_follows_the_injected_clock()
    {
        var time = ClockAt(WebhookVectors.Timestamp);
        var oldest = WebhookVectors.Timestamp - N;

        Assert.Equal(300, N);
        Assert.True(McpWebhookVerifier.WithinTolerance(oldest, time));
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(McpWebhookVerifier.WithinTolerance(oldest, time));
        Assert.True(McpWebhookVerifier.WithinTolerance(oldest + 1, time));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC4 a timestamp at the ends of the range is refused without "
        + "overflow")]
    public void Extreme_timestamps_are_refused()
    {
        var time = ClockAt(WebhookVectors.Timestamp);

        Assert.False(McpWebhookVerifier.WithinTolerance(long.MinValue, time));
        Assert.False(McpWebhookVerifier.WithinTolerance(long.MaxValue, time));
        Assert.False(McpWebhookVerifier.WithinTolerance(0, time));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC3 AC4 a right signature outside the tolerance is refused and a wrong "
        + "one inside it too")]
    public void Verify_needs_both_the_tolerance_and_the_signature()
    {
        var time = ClockAt(WebhookVectors.Timestamp);
        time.Advance(TimeSpan.FromSeconds(N));
        Assert.True(Verify(WebhookVectors.AsciiSignature, time));

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(Verify(WebhookVectors.AsciiSignature, time));
        Assert.False(Verify(WebhookVectors.AsciiNextSecondSignature, ClockAt(WebhookVectors.Timestamp)));
    }

    [Fact(DisplayName = "[APIL-176] AC3 AC4 a missing signer, clock or id is an ArgumentNullException")]
    public void Missing_arguments_are_refused()
    {
        var time = ClockAt(WebhookVectors.Timestamp);

        Assert.Throws<ArgumentNullException>(() => McpWebhookVerifier.Verify(
            null!, WebhookVectors.Id, WebhookVectors.Timestamp, Body, WebhookVectors.AsciiSignature, time));
        Assert.Throws<ArgumentNullException>(() => McpWebhookVerifier.Verify(
            Signer, WebhookVectors.Id, WebhookVectors.Timestamp, Body, WebhookVectors.AsciiSignature, null!));
        Assert.Throws<ArgumentNullException>(() => McpWebhookVerifier.WithinTolerance(1, null!));
        Assert.Throws<ArgumentNullException>(() => McpWebhookVerifier.Verify(
            Signer, null!, WebhookVectors.Timestamp, Body, WebhookVectors.AsciiSignature, time));
    }
}
