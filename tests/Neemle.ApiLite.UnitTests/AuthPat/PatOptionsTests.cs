using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PatOptionsTests
{
    [Fact(DisplayName = "[UC-031] [APIL-135 AC3] the defaults: provider name pat, Authorization: Bearer, no prefix, "
        + "256 characters")]
    public void The_defaults()
    {
        var options = new PatOptions();

        Assert.Equal("pat", options.Name);
        Assert.Null(options.HeaderName);
        Assert.Null(options.Prefix);
        Assert.Equal(256, options.MaxTokenLength);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC3] the options are kept as given")]
    public void The_options_are_kept()
    {
        var options = new PatOptions { Name = "a.b_c-1", HeaderName = "X-Pat", Prefix = "pat_", MaxTokenLength = 99 };

        Assert.Equal("a.b_c-1", options.Name);
        Assert.Equal("X-Pat", options.HeaderName);
        Assert.Equal("pat_", options.Prefix);
        Assert.Equal(99, options.MaxTokenLength);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC8] a header and a prefix set to null are the defaults again")]
    public void Null_is_the_default()
    {
        var options = new PatOptions { HeaderName = null, Prefix = null };

        Assert.Null(options.HeaderName);
        Assert.Null(options.Prefix);
    }

    [Theory(DisplayName = "[UC-031] [APIL-135 AC3] a name that is not a provider name is refused")]
    [InlineData("")]
    [InlineData("with space")]
    [InlineData("slash/name")]
    public void A_bad_name_is_refused(string name) =>
        Assert.Throws<ArgumentException>(() => new PatOptions { Name = name });

    [Theory(DisplayName = "[UC-031] [APIL-135 AC5] a header name that is not an HTTP token is refused")]
    [InlineData("")]
    [InlineData("X Pat")]
    [InlineData("X:Pat")]
    public void A_bad_header_name_is_refused(string name) =>
        Assert.Throws<ArgumentException>(() => new PatOptions { HeaderName = name });

    [Theory(DisplayName = "[UC-031] [APIL-135 AC8] a prefix that no token could carry is refused")]
    [InlineData("")]
    [InlineData("pat ")]
    [InlineData("pat\"")]
    [InlineData("pét_")]
    public void A_bad_prefix_is_refused(string prefix) =>
        Assert.Throws<ArgumentException>(() => new PatOptions { Prefix = prefix });

    [Theory(DisplayName = "[UC-031] [APIL-135 AC3] a length bound that is not positive is refused")]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void A_bound_that_is_not_positive_is_refused(int bound) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new PatOptions { MaxTokenLength = bound });

    [Fact(DisplayName = "[UC-031] [APIL-135 AC1] the provider needs a lookup delegate, and a request to look at")]
    public async Task The_provider_refuses_nothing_to_work_with()
    {
        Assert.Throws<ArgumentNullException>(() => new PatAuthenticationProvider(null!));
        var provider = new PatAuthenticationProvider(PatLookups.Accepting().Ask);

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => provider.AuthenticateAsync(null!, CancellationToken.None));
    }
}
