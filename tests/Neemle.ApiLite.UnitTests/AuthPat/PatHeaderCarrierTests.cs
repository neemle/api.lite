using Microsoft.AspNetCore.Http;
using Xunit;
using static Neemle.ApiLite.Tests.PatKit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PatHeaderCarrierTests
{
    private const string Token = "tok-1";

    private static async Task<(AuthResult Result, PatLookups Lookups)> Offer(DefaultHttpContext context)
    {
        var lookups = PatLookups.Accepting();
        var provider = Provider(lookups, new PatOptions { HeaderName = "X-Pat" });
        return (await Present(provider, context), lookups);
    }

    [Theory(DisplayName = "[UC-031] [APIL-135 AC5] a named header carries the token as its whole value, whatever the "
        + "letter case of the header name")]
    [InlineData("X-Pat")]
    [InlineData("x-pat")]
    [InlineData("X-PAT")]
    public async Task The_named_header_is_the_carrier(string name)
    {
        var (result, lookups) = await Offer(Header(name, Token));

        Assert.Equal(AuthResultKind.Authenticated, result.Kind);
        Assert.Equal([Token], lookups.Tokens);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC5] a request without the named header is Anonymous and is not looked up")]
    public async Task No_header_is_anonymous()
    {
        var (result, lookups) = await Offer(Context());

        Assert.Equal(AuthResultKind.Anonymous, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC7] two values of the named header are Failed, the first never "
        + "wins, and the delegate is not called")]
    [InlineData("tok-1", "tok-2")]
    [InlineData("tok-1", "tok-1")]
    [InlineData("tok-1", "")]
    public async Task Two_values_are_failed(string first, string second)
    {
        var (result, lookups) = await Offer(Header("X-Pat", first, second));

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC7] an empty named header with no prefix is Failed, never "
        + "Anonymous, and is not looked up")]
    public async Task An_empty_value_is_failed()
    {
        var (result, lookups) = await Offer(Header("X-Pat", ""));

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC3] a named header value with a scheme word in front is not a "
        + "token: Failed, not looked up")]
    public async Task A_scheme_word_is_not_part_of_the_token()
    {
        var (result, lookups) = await Offer(Header("X-Pat", "Bearer " + Token));

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }
}
