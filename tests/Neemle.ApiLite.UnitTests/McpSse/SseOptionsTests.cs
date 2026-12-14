using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SseOptionsTests
{
    [Fact(DisplayName = "[APIL-91] a host reads time from TimeProvider.System and keeps a quiet stream alive every "
                      + "15 s until it says otherwise")]
    public void The_defaults()
    {
        var options = new McpOptions();

        Assert.Same(TimeProvider.System, options.TimeProvider);
        Assert.Equal(TimeSpan.FromSeconds(15), options.KeepAlive);
    }

    [Fact(DisplayName = "[APIL-91] no time provider is refused and the one set stays")]
    public void No_time_provider_is_refused()
    {
        var time = new ManualTimeProvider();
        var options = new McpOptions { TimeProvider = time };

        Assert.Throws<ArgumentNullException>(() => options.TimeProvider = null!);

        Assert.Same(time, options.TimeProvider);
    }

    [Theory(DisplayName = "[APIL-91] a keep-alive interval a timer cannot hold is refused at configuration")]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData((int.MaxValue + 1L) * TimeSpan.TicksPerMillisecond)]
    public void An_unusable_interval_is_refused(long ticks)
    {
        var options = new McpOptions();

        Assert.Throws<ArgumentOutOfRangeException>(() => options.KeepAlive = TimeSpan.FromTicks(ticks));

        Assert.Equal(TimeSpan.FromSeconds(15), options.KeepAlive);
    }

    [Theory(DisplayName = "[APIL-91] a positive interval up to the timer's limit is taken")]
    [InlineData(1L)]
    [InlineData(int.MaxValue * TimeSpan.TicksPerMillisecond)]
    public void A_usable_interval_is_taken(long ticks)
    {
        var options = new McpOptions { KeepAlive = TimeSpan.FromTicks(ticks) };

        Assert.Equal(TimeSpan.FromTicks(ticks), options.KeepAlive);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-91] [APIL-176 AC4] the webhook timestamp window is measured by the "
                      + "time provider set on McpOptions")]
    public void The_webhook_window_follows_the_options_time_provider()
    {
        var time = new ManualTimeProvider();
        var options = new McpOptions { TimeProvider = time };
        var signer = new McpWebhookSigner("whsec_" + Convert.ToBase64String(new byte[McpWebhookSigner.MinKeyBytes]));
        var stamp = options.TimeProvider.GetUtcNow().ToUnixTimeSeconds();
        var signature = signer.Sign("msg_1", stamp, [], "s")
            .Single(h => h.Key == McpWebhookSigner.SignatureHeader).Value;

        time.Advance(TimeSpan.FromSeconds(McpWebhookVerifier.ToleranceSeconds));
        Assert.True(McpWebhookVerifier.Verify(signer, "msg_1", stamp, [], signature, options.TimeProvider));
        time.Advance(TimeSpan.FromSeconds(1));

        Assert.False(McpWebhookVerifier.Verify(signer, "msg_1", stamp, [], signature, options.TimeProvider));
    }
}
