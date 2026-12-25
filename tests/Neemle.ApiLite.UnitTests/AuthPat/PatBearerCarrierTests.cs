using Microsoft.AspNetCore.Http;
using Xunit;
using static Neemle.ApiLite.Tests.PatKit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PatBearerCarrierTests
{
    private const string Token = "tok-1";

    private static async Task<(AuthResult Result, PatLookups Lookups)> Offer(DefaultHttpContext context)
    {
        var lookups = PatLookups.Accepting();
        return (await Present(Provider(lookups), context), lookups);
    }

    [Theory(DisplayName = "[UC-031] [APIL-135 AC5] the Bearer scheme word is accepted in any letter case")]
    [InlineData("Bearer")]
    [InlineData("bearer")]
    [InlineData("BEARER")]
    [InlineData("bEaReR")]
    public async Task The_scheme_word_is_case_insensitive(string scheme)
    {
        var (result, lookups) = await Offer(Header("Authorization", scheme + " " + Token));

        Assert.Equal(AuthResultKind.Authenticated, result.Kind);
        Assert.Equal([Token], lookups.Tokens);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC5] more than one space between the scheme and the token is read as one "
        + "separator")]
    public async Task Several_spaces_separate_the_scheme_from_the_token()
    {
        var (result, lookups) = await Offer(Header("Authorization", "Bearer    " + Token));

        Assert.Equal(AuthResultKind.Authenticated, result.Kind);
        Assert.Equal([Token], lookups.Tokens);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC3] a tab after the separating space belongs to the token: Failed, "
        + "and the delegate is not called")]
    public async Task A_tab_before_the_token_is_failed()
    {
        var (result, lookups) = await Offer(Header("Authorization", "Bearer \t" + Token));

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Theory(DisplayName = "[UC-031] [APIL-135 AC5] a credential of another scheme is Anonymous and is not looked up")]
    [InlineData("Basic dXNlcjpwYXNz")]
    [InlineData("Basic")]
    [InlineData("Digest tok-1")]
    [InlineData("Bearerx tok-1")]
    [InlineData("Token tok-1")]
    [InlineData("tok-1")]
    public async Task Another_scheme_is_not_this_providers_credential(string value)
    {
        var (result, lookups) = await Offer(Header("Authorization", value));

        Assert.Equal(AuthResultKind.Anonymous, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC5] a request with no Authorization header is Anonymous and is not "
        + "looked up")]
    public async Task No_credential_is_anonymous()
    {
        var (result, lookups) = await Offer(Context());

        Assert.Equal(AuthResultKind.Anonymous, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC7] Authorization: Bearer with an empty token and no prefix is "
        + "Failed, never Anonymous, and is not looked up")]
    [InlineData("Bearer")]
    [InlineData("Bearer ")]
    [InlineData("Bearer     ")]
    [InlineData("bearer")]
    public async Task An_empty_token_is_failed(string value)
    {
        var (result, lookups) = await Offer(Header("Authorization", value));

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC7] two Authorization header values are Failed whatever they "
        + "hold, the first never wins, and the delegate is not called")]
    [InlineData("Bearer tok-1", "Bearer tok-2")]
    [InlineData("Bearer tok-1", "Bearer tok-1")]
    [InlineData("Basic dXNlcjpwYXNz", "Bearer tok-1")]
    [InlineData("Bearer tok-1", "Basic dXNlcjpwYXNz")]
    [InlineData("Bearer tok-1", "")]
    public async Task Two_values_are_failed(string first, string second)
    {
        var (result, lookups) = await Offer(Header("Authorization", first, second));

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC7] three Authorization header values are Failed")]
    public async Task Three_values_are_failed()
    {
        var (result, lookups) = await Offer(Header("Authorization", "Bearer a", "Bearer b", "Bearer c"));

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }

    [Theory(DisplayName = "[UC-031] [APIL-135 AC5] a token in the query string is ignored: with no header the request "
        + "is Anonymous and with a header the header's token is the one looked up")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_query_string_is_not_a_carrier(bool withHeader)
    {
        var context = withHeader ? Bearer(Token) : Context();
        context.Request.QueryString = new QueryString("?access_token=query-tok&token=query-tok");

        var (result, lookups) = await Offer(context);

        Assert.Equal(withHeader ? AuthResultKind.Authenticated : AuthResultKind.Anonymous, result.Kind);
        Assert.Equal(withHeader ? new[] { Token } : [], lookups.Tokens);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC5] an Authorization header is ignored when the carrier is a named "
        + "header")]
    public async Task A_named_header_provider_does_not_read_authorization()
    {
        var lookups = PatLookups.Accepting();
        var provider = Provider(lookups, new PatOptions { HeaderName = "X-Pat" });

        var result = await Present(provider, Bearer(Token));

        Assert.Equal(AuthResultKind.Anonymous, result.Kind);
        Assert.Equal(0, lookups.Calls);
    }
}
