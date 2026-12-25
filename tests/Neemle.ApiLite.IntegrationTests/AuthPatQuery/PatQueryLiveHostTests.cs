using System.Net;
using System.Text;
using Xunit;
using static Neemle.ApiLite.Tests.PatLiveHost;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class PatQueryLiveHostTests
{
    private const string Query = "?access_token=" + Token;
    private const string Header = "Bearer " + Token;

    private static PatOptions Carrier(bool on) => new() { AllowQueryToken = on };

    private static HttpRequestMessage Request(
        bool mcp, string query = "", string? authorization = null, string header = "Authorization")
    {
        var request = mcp
            ? new HttpRequestMessage(HttpMethod.Post, "/mcp" + query)
            {
                Content = new StringContent(Initialize, Encoding.UTF8, "application/json"),
            }
            : new HttpRequestMessage(HttpMethod.Get, ProtectedPath + query);
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation(header, authorization);
        }

        return request;
    }

    private static async Task<HttpStatusCode> Send(PatLiveHost live, HttpRequestMessage request)
    {
        using var message = request;
        using var response = await live.Client.SendAsync(message);
        return response.StatusCode;
    }

    [Theory(DisplayName = "[UC-031] [APIL-159 AC7] over real HTTP with the carrier on a query token and a header "
        + "token each authenticate, on REST and on MCP, and no later provider is asked", Timeout = 60000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task With_the_carrier_on_both_carriers_authenticate(bool mcp)
    {
        await using var live = await StartAsync(options: Carrier(true));

        var query = await Send(live, Request(mcp, Query));
        var header = await Send(live, Request(mcp, authorization: Header));

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (query, header));
        Assert.Equal(2, live.Lookups);
        Assert.Equal(0, live.McpSecond.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC2] over real HTTP a token in the header and in the query, a "
        + "repeated parameter and an empty value are a 401 on REST and on MCP, with no lookup and no later provider",
        Timeout = 60000)]
    [InlineData(false, Query, Header)]
    [InlineData(true, Query, Header)]
    [InlineData(false, Query + "&access_token=" + Token, null)]
    [InlineData(true, Query + "&access_token=" + Token, null)]
    [InlineData(false, Query + "&Access_Token=other", null)]
    [InlineData(true, Query + "&Access_Token=other", null)]
    [InlineData(false, "?access_token", null)]
    [InlineData(true, "?access_token=", null)]
    public async Task Conflicting_carriers_are_a_401(bool mcp, string query, string? authorization)
    {
        await using var live = await StartAsync(options: Carrier(true));

        var status = await Send(live, Request(mcp, query, authorization));

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal(0, live.Lookups);
        Assert.Equal(0, live.McpSecond.Calls);
    }

    [Theory(DisplayName = "[UC-031] [APIL-159 AC1] over real HTTP with the carrier off the query is not read, so the "
        + "later MCP provider is asked, and the header carrier answers as before", Timeout = 60000)]
    [InlineData(false, HttpStatusCode.Unauthorized, 0)]
    [InlineData(true, HttpStatusCode.OK, 1)]
    public async Task With_the_carrier_off_the_query_is_not_read(bool mcp, HttpStatusCode expected, int later)
    {
        await using var live = await StartAsync(options: Carrier(false));

        var query = await Send(live, Request(mcp, Query));

        Assert.Equal(expected, query);
        Assert.Equal(0, live.Lookups);
        Assert.Equal(later, live.McpSecond.Calls);
        Assert.Equal(HttpStatusCode.OK, await Send(live, Request(mcp, Query, Header)));
        Assert.Equal(1, live.Lookups);
    }

    [Fact(DisplayName = "[UC-031] [APIL-159 AC1] over real HTTP with the carrier off and a named header, the header "
        + "authenticates and the query is not read", Timeout = 60000)]
    public async Task With_the_carrier_off_a_named_header_answers_alone()
    {
        await using var live = await StartAsync(options: new PatOptions { HeaderName = "X-Pat" });

        var query = await Send(live, Request(mcp: false, Query));
        var header = await Send(live, Request(mcp: false, Query, Token, "X-Pat"));

        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.OK), (query, header));
        Assert.Equal(1, live.Lookups);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-159 AC5] over real HTTP with a named header and a prefix, only values "
        + "with the prefix are this provider's, whichever carrier they are in", Timeout = 60000)]
    [InlineData("?access_token=pat_q", "other", HttpStatusCode.OK, 1)]
    [InlineData("?access_token=other", "pat_h", HttpStatusCode.OK, 1)]
    [InlineData("?access_token=pat_q", "pat_h", HttpStatusCode.Unauthorized, 0)]
    [InlineData("?access_token=other", "other", HttpStatusCode.Unauthorized, 0)]
    public async Task A_prefix_decides_ownership(string query, string header, HttpStatusCode expected, int lookups)
    {
        var options = new PatOptions { AllowQueryToken = true, HeaderName = "X-Pat", Prefix = "pat_" };
        await using var live = await StartAsync(
            (_, _) => ValueTask.FromResult<PatIdentity?>(new PatIdentity(Subject, "live-id-4")), options);

        var status = await Send(live, Request(mcp: false, query, header, "X-Pat"));

        Assert.Equal(expected, status);
        Assert.Equal(lookups, live.Lookups);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-159 AC4] over real HTTP the decoded value is read: %2B is a plus, a raw "
        + "+ is a space and is a 401 without a lookup", Timeout = 60000)]
    public async Task The_value_is_the_decoded_one()
    {
        await using var live = await StartAsync(
            (token, _) => ValueTask.FromResult(token == "ab+cd" ? new PatIdentity(Subject, "live-id-5") : null),
            Carrier(true));

        var encoded = await Send(live, Request(mcp: false, "?access_token=ab%2Bcd"));
        var raw = await Send(live, Request(mcp: false, "?access_token=ab+cd"));

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Unauthorized), (encoded, raw));
        Assert.Equal(1, live.Lookups);
    }
}
