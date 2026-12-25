using System.Text;
using Microsoft.AspNetCore.Http;
using Xunit;
using static Neemle.ApiLite.Tests.PatQueryKit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PatQueryCarrierTests
{
    private const string Plain = "?access_token=" + Token;

    private static void Accepted((AuthResult Result, PatLookups Lookups) offer, string token)
    {
        Assert.Equal(AuthResultKind.Authenticated, offer.Result.Kind);
        Assert.Equal([token], offer.Lookups.Tokens);
    }

    private static void Unread((AuthResult Result, PatLookups Lookups) offer, AuthResultKind kind)
    {
        Assert.Equal(kind, offer.Result.Kind);
        Assert.Equal(0, offer.Lookups.Calls);
    }

    [Theory(DisplayName = "[UC-031] [APIL-159 AC1] by default a token in the query string is not read: Anonymous, "
        + "no lookup, however it is repeated, with the Bearer carrier and with a named header")]
    [InlineData(null, Plain)]
    [InlineData("X-Pat", Plain)]
    [InlineData(null, "?access_token=a&access_token=b")]
    [InlineData(null, "?access_token=")]
    public async Task The_query_is_off_by_default(string? header, string query)
    {
        var offer = await Offer(Query(query), new PatOptions { HeaderName = header });

        Unread(offer, AuthResultKind.Anonymous);
        Assert.False(new PatOptions().AllowQueryToken);
    }

    [Fact(DisplayName = "[UC-031] [APIL-159 AC1] by default a header token beside a query token authenticates by the "
        + "header alone")]
    public async Task By_default_the_query_does_not_conflict()
    {
        var context = Query(Plain).And("Authorization", "Bearer " + HeaderToken);

        Accepted(await Offer(context, new PatOptions()), HeaderToken);
    }

    [Theory(DisplayName = "[UC-031] [APIL-159 AC1] with the option on a token in access_token authenticates, beside "
        + "the Bearer carrier and beside a named header")]
    [InlineData(null)]
    [InlineData("X-Pat")]
    public async Task The_query_carries_the_token(string? header)
    {
        Accepted(await Offer(Query("?page=2&" + Plain[1..]), On(header)), Token);
    }

    [Theory(DisplayName = "[UC-031] [APIL-159 AC1] with the option on a token in the header carrier alone still "
        + "authenticates")]
    [InlineData(null, "Authorization", "Bearer " + HeaderToken)]
    [InlineData("X-Pat", "X-Pat", HeaderToken)]
    public async Task The_header_still_carries_the_token(string? header, string name, string value)
    {
        Accepted(await Offer(Query("?page=2").And(name, value), On(header)), HeaderToken);
    }

    [Theory(DisplayName = "[UC-031] [APIL-159 AC1] the parameter name is read in any letter case and percent-encoded, "
        + "as ASP.NET Core matches it")]
    [InlineData("?ACCESS_TOKEN=" + Token)]
    [InlineData("?Access_Token=" + Token)]
    [InlineData("?access%5Ftoken=" + Token)]
    public async Task The_name_is_matched_as_the_framework_matches_it(string query)
    {
        Accepted(await Offer(Query(query), On()), Token);
    }

    [Theory(DisplayName = "[UC-031] [APIL-159 AC1] no other parameter is a carrier: Anonymous and no lookup")]
    [InlineData("")]
    [InlineData("?token=" + Token)]
    [InlineData("?access_token[]=" + Token)]
    [InlineData("?x_access_token=" + Token)]
    public async Task Other_parameters_are_not_read(string query)
    {
        Unread(await Offer(Query(query), On()), AuthResultKind.Anonymous);
    }

    [Fact(DisplayName = "[UC-031] [APIL-159 AC1] an access_token in a form body is never read")]
    public async Task A_form_body_is_not_a_carrier()
    {
        var context = Query("");
        context.Request.Method = "POST";
        context.Request.ContentType = "application/x-www-form-urlencoded";
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("access_token=" + Token));

        Unread(await Offer(context, On()), AuthResultKind.Anonymous);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-159 AC4] a query token of 256 characters is looked up; 257 is Failed "
        + "without a delegate call")]
    public async Task The_length_bound_applies()
    {
        var edge = new string('a', 256);

        Accepted(await Offer(Query("?access_token=" + edge), On()), edge);
        Unread(await Offer(Query("?access_token=" + edge + "a"), On()), AuthResultKind.Failed);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC4] the value is the decoded one: a raw + arrives as a space, "
        + "and it and any other character a token cannot have are Failed without a delegate call")]
    [InlineData("?access_token=ab+cd")]
    [InlineData("?access_token=ab%20cd")]
    [InlineData("?access_token=ab,cd")]
    [InlineData("?access_token=ab%22cd")]
    [InlineData("?access_token=%20")]
    public async Task The_token_charset_applies(string query)
    {
        Unread(await Offer(Query(query), On()), AuthResultKind.Failed);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-159 AC4] %2B arrives as + and is accepted")]
    public async Task An_encoded_plus_is_a_plus()
    {
        Accepted(await Offer(Query("?access_token=ab%2Bcd"), On()), "ab+cd");
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC4] an empty value with no prefix configured is Failed, never "
        + "Anonymous, and is not looked up")]
    [InlineData("?access_token=")]
    [InlineData("?access_token")]
    public async Task An_empty_value_is_failed(string query)
    {
        Unread(await Offer(Query(query), On()), AuthResultKind.Failed);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC4] with a prefix a single empty or non-prefixed value is not "
        + "this provider's: Anonymous and no lookup")]
    [InlineData("?access_token=")]
    [InlineData("?access_token")]
    [InlineData("?access_token=other-1")]
    [InlineData("?access_token=PAT_1")]
    public async Task A_value_without_the_prefix_is_anonymous(string query)
    {
        Unread(await Offer(Query(query), On(prefix: "pat_")), AuthResultKind.Anonymous);
    }

    [Fact(DisplayName = "[UC-031] [APIL-159 AC4] with a prefix a prefixed query value authenticates")]
    public async Task A_prefixed_value_authenticates()
    {
        Accepted(await Offer(Query("?access_token=pat_1"), On(prefix: "pat_")), "pat_1");
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-159 AC4] an unknown query token is Failed after one lookup")]
    public async Task An_unknown_token_is_failed()
    {
        var lookups = PatLookups.Unknown();

        var result = await PatKit.Present(PatKit.Provider(lookups, On()), Query(Plain));

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal([Token], lookups.Tokens);
    }
}
