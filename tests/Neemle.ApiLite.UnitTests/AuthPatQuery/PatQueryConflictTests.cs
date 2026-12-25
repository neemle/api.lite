using Xunit;
using static Neemle.ApiLite.Tests.PatQueryKit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PatQueryConflictTests
{
    private const string Plain = "?access_token=" + Token;
    private const string Bearer = "Bearer " + HeaderToken;

    private static void Refused((AuthResult Result, PatLookups Lookups) offer)
    {
        Assert.Equal(AuthResultKind.Failed, offer.Result.Kind);
        Assert.Equal(0, offer.Lookups.Calls);
    }

    private static void Took((AuthResult Result, PatLookups Lookups) offer, string token)
    {
        Assert.Equal(AuthResultKind.Authenticated, offer.Result.Kind);
        Assert.Equal([token], offer.Lookups.Tokens);
    }

    private static void Ignored((AuthResult Result, PatLookups Lookups) offer)
    {
        Assert.Equal(AuthResultKind.Anonymous, offer.Result.Kind);
        Assert.Equal(0, offer.Lookups.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC2] a token in the Bearer header and in the query is Failed, "
        + "the same token twice included, and the delegate is never called")]
    [InlineData(Bearer)]
    [InlineData("Bearer " + Token)]
    public async Task Bearer_and_query_are_failed(string authorization)
    {
        Refused(await Offer(Query(Plain).And("Authorization", authorization), On()));
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC2] a token in a named header and in the query is Failed, the "
        + "same token twice included, and the delegate is never called")]
    [InlineData(HeaderToken)]
    [InlineData(Token)]
    public async Task Named_header_and_query_are_failed(string value)
    {
        Refused(await Offer(Query(Plain).And("X-Pat", value), On("X-Pat")));
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC2] a repeated query parameter is Failed, with two values, with "
        + "the same value twice, in two letter cases or with an empty one, and the delegate is never called")]
    [InlineData(null, "?access_token=tok-a&access_token=tok-b")]
    [InlineData(null, "?access_token=tok-a&access_token=tok-a")]
    [InlineData(null, "?access_token=tok-a&Access_Token=tok-b")]
    [InlineData(null, "?access_token=tok-a&access_token=")]
    [InlineData(null, "?access_token=&access_token=")]
    [InlineData("pat_", "?access_token=pat_a&access_token=pat_b")]
    [InlineData("pat_", "?access_token=other&access_token=other")]
    [InlineData("pat_", "?access_token=&access_token=pat_b")]
    public async Task A_repeated_parameter_is_failed(string? prefix, string query)
    {
        Refused(await Offer(Query(query), On(prefix: prefix)));
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC2] a repeated query parameter is Failed even beside a header "
        + "that is not this provider's")]
    [InlineData("Basic dXNlcjpwYXNz")]
    [InlineData("Digest x")]
    public async Task A_repeated_parameter_is_failed_beside_another_scheme(string authorization)
    {
        var context = Query("?access_token=tok-a&access_token=tok-b").And("Authorization", authorization);

        Refused(await Offer(context, On()));
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC2] a refused query value beside a header token is Failed, never "
        + "the header alone")]
    [InlineData("?access_token=")]
    [InlineData("?access_token=tok-a&access_token=tok-b")]
    public async Task A_refused_query_is_failed_beside_a_header_token(string query)
    {
        Refused(await Offer(Query(query).And("Authorization", Bearer), On()));
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC5] a refused header beside a query token, or beside none, is "
        + "Failed: two header values, and a Bearer word with no token")]
    [InlineData(Plain, "Bearer a", "Bearer b")]
    [InlineData("", "Bearer a", "Bearer b")]
    [InlineData(Plain, "Bearer", null)]
    [InlineData("", "Bearer", null)]
    public async Task A_refused_header_is_failed(string query, string first, string? second)
    {
        string[] values = second is null ? [first] : [first, second];

        Refused(await Offer(Query(query).And("Authorization", values), On()));
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC5] no header, or another Authorization scheme, is not a header "
        + "token: the query token alone decides")]
    [InlineData(null)]
    [InlineData("Basic dXNlcjpwYXNz")]
    [InlineData("Digest x")]
    public async Task Another_scheme_leaves_the_query_to_decide(string? authorization)
    {
        var context = authorization is null ? Query(Plain) : Query(Plain).And("Authorization", authorization);

        Took(await Offer(context, On()), Token);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-159 AC5] another Authorization scheme and no query token is Anonymous")]
    public async Task Another_scheme_and_no_query_is_anonymous()
    {
        Ignored(await Offer(Query("").And("Authorization", "Basic dXNlcjpwYXNz"), On()));
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC5] with a prefix a non-prefixed header token is not one: the "
        + "prefixed query token decides")]
    [InlineData(null, "Authorization", "Bearer other-1")]
    [InlineData("X-Pat", "X-Pat", "other-1")]
    [InlineData("X-Pat", "X-Pat", "")]
    public async Task A_non_prefixed_header_leaves_the_query_to_decide(string? header, string name, string value)
    {
        var context = Query("?access_token=pat_query").And(name, value);

        Took(await Offer(context, On(header, "pat_")), "pat_query");
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC5] with a prefix a non-prefixed or empty query value is not "
        + "one: the prefixed header token decides")]
    [InlineData("?access_token=other-1")]
    [InlineData("?access_token=")]
    public async Task A_non_prefixed_query_leaves_the_header_to_decide(string query)
    {
        var context = Query(query).And("Authorization", "Bearer pat_header");

        Took(await Offer(context, On(prefix: "pat_")), "pat_header");
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC5] with a prefix, two prefixed carriers are Failed")]
    [InlineData(null, "Authorization", "Bearer pat_header")]
    [InlineData("X-Pat", "X-Pat", "pat_header")]
    public async Task Two_prefixed_carriers_are_failed(string? header, string name, string value)
    {
        Refused(await Offer(Query("?access_token=pat_query").And(name, value), On(header, "pat_")));
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-159 AC5] with a prefix, two carriers that are both not this provider's "
        + "are Anonymous")]
    public async Task Two_foreign_values_are_anonymous()
    {
        var context = Query("?access_token=other-1").And("Authorization", "Bearer other-2");

        Ignored(await Offer(context, On(prefix: "pat_")));
    }
}
