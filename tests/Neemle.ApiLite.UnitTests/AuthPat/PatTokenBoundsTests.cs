using Xunit;
using static Neemle.ApiLite.Tests.PatKit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PatTokenBoundsTests
{
    private static async Task<(AuthResult Result, PatLookups Lookups)> Offer(string token, PatOptions? options = null)
    {
        var lookups = PatLookups.Accepting();
        return (await Bearing(lookups, token, options), lookups);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC3] a token of exactly 256 characters reaches the delegate and "
        + "authenticates")]
    public async Task The_largest_token_is_looked_up()
    {
        var token = new string('a', 256);

        var (result, lookups) = await Offer(token);

        Assert.Equal(AuthResultKind.Authenticated, result.Kind);
        Assert.Equal([token], lookups.Tokens);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC3] a token of 257 characters is Failed and the delegate is not "
        + "called")]
    public async Task A_longer_token_is_refused_before_the_delegate()
    {
        var (result, lookups) = await Offer(new string('a', 257));

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC3] the length bound is the option: at it accepted, one over "
        + "Failed without a delegate call")]
    [InlineData(1)]
    [InlineData(40)]
    [InlineData(1000)]
    public async Task The_bound_is_the_option(int bound)
    {
        var options = new PatOptions { MaxTokenLength = bound };

        var (at, atLookups) = await Offer(new string('b', bound), options);
        var (over, overLookups) = await Offer(new string('b', bound + 1), options);

        Assert.Equal(AuthResultKind.Authenticated, at.Kind);
        Assert.Equal(1, atLookups.Calls);
        Assert.Equal(AuthResultKind.Failed, over.Kind);
        Assert.Equal(0, overLookups.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC3] a token holding a space, a control character, a quote, a "
        + "separator or a non-ASCII letter is Failed and the delegate is not called")]
    [InlineData(" ")]
    [InlineData("\t")]
    [InlineData("\u0001")]
    [InlineData("\u007f")]
    [InlineData("\"")]
    [InlineData("'")]
    [InlineData(",")]
    [InlineData(";")]
    [InlineData("\\")]
    [InlineData("é")]
    [InlineData("я")]
    [InlineData(" ")]
    public async Task A_disallowed_character_is_refused_before_the_delegate(string bad)
    {
        var (result, lookups) = await Offer("ab" + bad + "cd");

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC3] a trailing space is a disallowed character: Failed, the "
        + "delegate is not called")]
    public async Task A_trailing_space_is_refused()
    {
        var (result, lookups) = await Offer("abc ");

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC3] each of . _ ~ + / = - and the digits is accepted and "
        + "reaches the delegate")]
    [InlineData(".")]
    [InlineData("_")]
    [InlineData("~")]
    [InlineData("+")]
    [InlineData("/")]
    [InlineData("=")]
    [InlineData("-")]
    [InlineData("0123456789")]
    public async Task An_allowed_character_is_looked_up(string allowed)
    {
        var token = "Ab" + allowed + "Cd";

        var (result, lookups) = await Offer(token);

        Assert.Equal(AuthResultKind.Authenticated, result.Kind);
        Assert.Equal([token], lookups.Tokens);
    }
}
