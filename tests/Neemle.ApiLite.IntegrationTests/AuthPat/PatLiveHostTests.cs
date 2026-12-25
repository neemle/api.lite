using System.Net;
using System.Text;
using Xunit;
using static Neemle.ApiLite.Tests.PatLiveHost;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class PatLiveHostTests
{
    private const string Sentinel = "sentinel-pat-live-77c1d0e4";

    private static HttpRequestMessage Rest(string? token = null, string query = "")
    {
        var request = new HttpRequestMessage(HttpMethod.Get, ProtectedPath + query);
        if (token is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        }

        return request;
    }

    private static HttpRequestMessage Mcp(string? token = null, string query = "")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp" + query)
        {
            Content = new StringContent(Initialize, Encoding.UTF8, "application/json"),
        };
        if (token is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        }

        return request;
    }

    private static async Task<(HttpStatusCode Status, string Body)> Send(PatLiveHost live, HttpRequestMessage request)
    {
        using var message = request;
        using var response = await live.Client.SendAsync(message);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC1] over real HTTP a valid token authenticates on the REST action "
        + "(PAT second) and on MCP (PAT first) with the delegate's subject", Timeout = 60000)]
    public async Task A_valid_token_authenticates_on_both_surfaces()
    {
        await using var live = await StartAsync();

        var rest = await Send(live, Rest(Token));
        var mcp = await Send(live, Mcp(Token));

        Assert.Equal((HttpStatusCode.OK, "ran:" + Subject), rest);
        Assert.Equal(HttpStatusCode.OK, mcp.Status);
        Assert.Contains("\"protocolVersion\"", mcp.Body, StringComparison.Ordinal);
        Assert.Equal(2, live.Lookups);
        Assert.Equal(1, live.RestFirst.Calls);
        Assert.Equal(0, live.McpSecond.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC1] over real HTTP an unknown token is a 401 on the protected REST "
        + "action and on MCP, with no provider after the PAT asked on MCP", Timeout = 60000)]
    public async Task An_unknown_token_is_a_401_on_both_surfaces()
    {
        await using var live = await StartAsync();

        var rest = await Send(live, Rest("tok-unknown"));
        var mcp = await Send(live, Mcp("tok-unknown"));

        Assert.Equal(HttpStatusCode.Unauthorized, rest.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, mcp.Status);
        Assert.Equal(0, live.McpSecond.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC5] over real HTTP a token in the query string is ignored: no "
        + "lookup, a 401 on the protected action", Timeout = 60000)]
    public async Task A_token_in_the_query_is_ignored()
    {
        await using var live = await StartAsync();

        var rest = await Send(live, Rest(query: "?access_token=" + Token));
        var mcp = await Send(live, Mcp(query: "?access_token=" + Token));

        Assert.Equal(HttpStatusCode.Unauthorized, rest.Status);
        Assert.Equal(HttpStatusCode.OK, mcp.Status);
        Assert.Equal(0, live.Lookups);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC3] over real HTTP a token of 257 characters or with a bad "
        + "character is a 401 and never reaches the delegate", Timeout = 60000)]
    public async Task A_token_out_of_bounds_is_refused()
    {
        await using var live = await StartAsync();

        var long257 = await Send(live, Rest(new string('a', 257)));
        var quoted = await Send(live, Rest("ab\"cd"));
        var edge = await Send(live, Rest(new string('a', 256)));

        Assert.Equal(HttpStatusCode.Unauthorized, long257.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, quoted.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, edge.Status);
        Assert.Equal(1, live.Lookups);
    }

    [Fact(DisplayName = "[SEC][UC-033] [APIL-135 AC2] over real HTTP a sentinel token, accepted or refused, is in no "
        + "response and no logger line of the host", Timeout = 60000)]
    public async Task A_sentinel_token_is_not_logged()
    {
        await using var live = await StartAsync((token, _) =>
            ValueTask.FromResult<PatIdentity?>(token == Sentinel ? new PatIdentity(Subject, "live-id-2") : null));

        var accepted = await Send(live, Rest(Sentinel));
        var unknown = await Send(live, Rest(Sentinel + "x"));
        var mcp = await Send(live, Mcp(Sentinel + "x"));

        Assert.Equal(HttpStatusCode.OK, accepted.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, mcp.Status);
        Assert.DoesNotContain(Sentinel, live.Logs + accepted.Body + unknown.Body + mcp.Body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC4] over real HTTP a delegate that outlives ProviderTimeout is a "
        + "401 once the injected clock passes the bound, on REST and on MCP", Timeout = 60000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_delegate_past_the_bound_is_a_401(bool mcp)
    {
        var never = new TaskCompletionSource<PatIdentity?>();
        await using var live = await StartAsync((_, _) => new ValueTask<PatIdentity?>(never.Task));
        var sending = Send(live, mcp ? Mcp(Token) : Rest(Token));
        while (live.Lookups == 0)
        {
            await Task.Yield();
        }

        live.Time.Advance(Bound + TimeSpan.FromTicks(1));
        var reply = await sending;
        never.TrySetResult(new PatIdentity(Subject, "live-id-3"));

        Assert.Equal(HttpStatusCode.Unauthorized, reply.Status);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC4] over real HTTP a delegate that throws is a 401, never an "
        + "anonymous caller, on REST and on MCP", Timeout = 60000)]
    public async Task A_throwing_delegate_is_a_401()
    {
        await using var live = await StartAsync((token, _) => throw new InvalidOperationException(token));

        var rest = await Send(live, Rest(Token));
        var mcp = await Send(live, Mcp(Token));

        Assert.Equal(HttpStatusCode.Unauthorized, rest.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, mcp.Status);
        Assert.Equal(0, live.McpSecond.Calls);
    }
}
