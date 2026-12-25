using Microsoft.AspNetCore.Http;
using Xunit;
using static Neemle.ApiLite.Tests.PatKit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PatPrefixTests
{
    private const string Prefix = "pat_";

    private static async Task<(AuthResult Result, PatLookups Lookups)> Offer(
        DefaultHttpContext context, string? header = null)
    {
        var lookups = PatLookups.Accepting();
        var provider = Provider(lookups, new PatOptions { Prefix = Prefix, HeaderName = header });
        return (await Present(provider, context), lookups);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC8] with a prefix configured a token without it is Anonymous, "
        + "not looked up, so the next provider may handle it")]
    [InlineData("jwt.header.payload")]
    [InlineData("PAT_upper")]
    [InlineData("xpat_inside")]
    [InlineData("pat")]
    public async Task A_token_without_the_prefix_is_not_this_providers(string token)
    {
        var (result, lookups) = await Offer(Bearer(token));

        Assert.Equal(AuthResultKind.Anonymous, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC8] with a prefix configured an empty token after Bearer is "
        + "Anonymous, not Failed")]
    [InlineData("Bearer")]
    [InlineData("Bearer ")]
    public async Task An_empty_token_is_anonymous(string value)
    {
        var (result, lookups) = await Offer(Header("Authorization", value));

        Assert.Equal(AuthResultKind.Anonymous, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC8] a prefixed token is looked up as presented, prefix included, and the "
        + "bound counts it")]
    public async Task The_delegate_gets_the_token_as_presented()
    {
        var (result, lookups) = await Offer(Bearer(Prefix + "abc"));

        Assert.Equal(AuthResultKind.Authenticated, result.Kind);
        Assert.Equal([Prefix + "abc"], lookups.Tokens);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC8] a token that is only the prefix is not special: it is looked up")]
    public async Task A_bare_prefix_is_looked_up()
    {
        var (result, lookups) = await Offer(Bearer(Prefix));

        Assert.Equal(AuthResultKind.Authenticated, result.Kind);
        Assert.Equal([Prefix], lookups.Tokens);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC8] a prefixed token is still bounded: 257 characters Failed, not "
        + "looked up")]
    public async Task A_prefixed_token_is_bounded()
    {
        var (result, lookups) = await Offer(Bearer(Prefix + new string('a', 253)));

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC8] with a prefix, two Authorization values are still Failed")]
    public async Task Two_values_are_failed_with_a_prefix()
    {
        var (result, lookups) = await Offer(Header("Authorization", "Bearer pat_a", "Bearer other"));

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC8] on a named header a prefix rules the same way: without it or "
        + "empty is Anonymous, with it the token is looked up")]
    [InlineData("other-token", AuthResultKind.Anonymous)]
    [InlineData("", AuthResultKind.Anonymous)]
    [InlineData("pat_abc", AuthResultKind.Authenticated)]
    public async Task A_named_header_follows_the_prefix_rule(string value, AuthResultKind expected)
    {
        var (result, lookups) = await Offer(Header("X-Pat", value), "X-Pat");

        Assert.Equal(expected, result.Kind);
        Assert.Equal(expected == AuthResultKind.Authenticated ? 1 : 0, lookups.Calls);
    }
}
