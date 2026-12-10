using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-146 AC5, AC7, AC9 (MCP half): the step runs in the POST handler before the router, writes nothing itself, and
// the facade turns what it stashed into a caller: a user, an anonymous caller (every provider passed), or a refusal.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ChainMcpTests
{
    private const string Modern = "2026-07-28";

    private static FakeAuthenticationProvider Fake(string name, params FakeAuthStep[] steps) => new(name, steps);

    private static ChainHost Mcp(params IAuthenticationProvider[] providers) =>
        ChainHost.Start(o =>
        {
            foreach (var provider in providers) o.Auth.Mcp.Use(provider);
        }, rest: false);

    [Theory(DisplayName = "[SEC][UC-029] [APIL-146 F1] an MCP provider that rejects a credential gives 401 before the content-type check, with its challenge when it sent one, and is called")]
    [InlineData("failed", null)]
    [InlineData("challenge", "Bearer realm=\"chain\", error=\"invalid_token\"")]
    public async Task An_mcp_provider_authenticates_before_the_content_type_check(string kind, string? challenge)
    {
        var provider = Fake("a", kind == "failed" ? FakeAuthStep.Failed() : FakeAuthStep.Challenge(ChainHost.Bearer("invalid_token")));
        var host = Mcp(provider);

        var reply = await host.Rpc(contentType: "text/plain");

        Assert.Equal(401, reply.Status);
        Assert.Equal(challenge, reply.Challenge);
        Assert.Equal("{\"error\":\"Unauthorized\"}", reply.Body);
        Assert.Equal(1, provider.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC9] [OQ-009] every MCP provider Anonymous is an anonymous caller: the request goes on to the content-type check (415) and is not a 401")]
    public async Task All_anonymous_is_an_anonymous_caller()
    {
        var host = Mcp(Fake("a"), Fake("b"));

        var reply = await host.Rpc(contentType: "text/plain");

        Assert.Equal(415, reply.Status);
        Assert.Null(reply.Challenge);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 M17] the step writes no response of its own: a request the version header refuses still answers -32022, with a rejecting provider asked and not answered for")]
    public async Task The_step_writes_nothing()
    {
        var provider = Fake("a", FakeAuthStep.Failed());
        var host = Mcp(provider);

        var reply = await host.Send("/mcp", "POST", "application/json", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}",
            c => c.Request.Headers["MCP-Protocol-Version"] = "2999-01-01");

        Assert.Equal(400, reply.Status);
        Assert.Contains("-32022", reply.Body, StringComparison.Ordinal);
        Assert.Null(reply.Challenge);
        Assert.Equal(1, provider.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-146 AC5] a provider that throws, faults, fails, answers an undefined kind or nothing gives 401 on MCP and never reaches the next provider")]
    [InlineData("throws")]
    [InlineData("faults")]
    [InlineData("failed")]
    [InlineData("undefined kind")]
    [InlineData("no answer")]
    public async Task A_failing_mcp_provider_fails_closed(string how)
    {
        var first = how switch
        {
            "throws" => Fake("a", FakeAuthStep.Throw(new InvalidOperationException("boom"))),
            "faults" => Fake("a", FakeAuthStep.Fault(new InvalidOperationException("boom"))),
            "failed" => Fake("a", FakeAuthStep.Failed()),
            "undefined kind" => (IAuthenticationProvider)ScriptedProvider.Undefined(),
            _ => ScriptedProvider.NoAnswer(),
        };
        var next = Fake("b", FakeAuthStep.Authenticated(ChainHost.Principal()));
        var host = Mcp(first, next);

        var reply = await host.Rpc();

        Assert.Equal(401, reply.Status);
        Assert.Equal("{\"error\":\"Unauthorized\"}", reply.Body);
        Assert.Equal(0, next.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC5] an MCP provider that has not answered at the bound is Failed: pending one tick before it, 401 at it", Timeout = 20000)]
    public async Task The_mcp_time_bound_is_the_injected_clock()
    {
        var time = new ManualTimeProvider();
        var bound = TimeSpan.FromHours(1);
        var host = ChainHost.Start(o =>
        {
            o.Auth.ProviderTimeout = bound;
            o.Auth.Mcp.Use(ScriptedProvider.Deaf(new TaskCompletionSource<AuthResult?>()));
        }, time, rest: false);

        var (request, context) = await host.Begin("/mcp", "POST", "application/json", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}");
        time.Advance(bound - TimeSpan.FromTicks(1));
        Assert.False(await Settle.Becomes(() => request.IsCompleted));
        time.Advance(TimeSpan.FromTicks(1));
        await request;

        Assert.Equal(401, context.Response.StatusCode);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-146 AC9] [OQ-019.10] with every MCP provider Anonymous each method is served with the same anonymous caller, none refused for want of a credential")]
    [InlineData("initialize")]
    [InlineData("ping")]
    [InlineData("tools/list")]
    public async Task Every_method_is_served_to_the_anonymous_caller(string method)
    {
        var provider = Fake("a");
        var host = Mcp(provider);

        var reply = await host.Rpc(method);

        Assert.Equal(200, reply.Status);
        Assert.Contains("\"result\"", reply.Body, StringComparison.Ordinal);
        Assert.Equal(1, provider.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-146 AC9] [OQ-019.10] the modern era's discovery method is handled with the caller the chain decided: anonymous for every provider Anonymous, the user for an authenticated one, a refusal otherwise")]
    [InlineData("anonymous", 200, "\"user\":null")]
    [InlineData("authenticated", 200, "\"user\":\"user-1\"")]
    [InlineData("failed", 401, null)]
    public async Task The_modern_discovery_method_sees_the_decided_caller(string kind, int status, string? seen)
    {
        var table = new McpModernMethodTable(new Dictionary<string, McpModernHandler>
        {
            ["server/discover"] = call => Task.FromResult(McpEraResult.Json(
                200, McpWire.Envelope(call.Id, "{\"user\":" + (call.Caller.UserId is { } u ? "\"" + u + "\"" : "null") + "}"))),
        });
        var provider = Fake("a", kind switch
        {
            "anonymous" => FakeAuthStep.Anonymous(),
            "authenticated" => FakeAuthStep.Authenticated(ChainHost.Principal()),
            _ => FakeAuthStep.Failed(),
        });
        var host = ChainHost.Start(
            o =>
            {
                o.Mcp.Eras = McpEras.Both;
                o.Auth.Mcp.Use(provider);
            },
            rest: false, configureServices: s => s.AddSingleton(table));

        var reply = await host.Send("/mcp", "POST", "application/json", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"server/discover\"}",
            c =>
            {
                c.Request.Headers["MCP-Protocol-Version"] = Modern;
                c.Request.Headers["Mcp-Method"] = "server/discover";
            });

        Assert.Equal(status, reply.Status);
        if (seen is not null) Assert.Contains(seen, reply.Body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC7] the chain runs once per POST: one tools/list asks each provider once, and a second POST asks again")]
    public async Task The_chain_runs_once_per_post()
    {
        var provider = Fake("a", FakeAuthStep.Authenticated(ChainHost.Principal()));
        var host = Mcp(provider);

        await host.Rpc("tools/list");
        Assert.Equal(1, provider.Calls);
        await host.Rpc("tools/list");

        Assert.Equal(2, provider.Calls);
    }

    [Theory(DisplayName = "[UC-029] [APIL-146] a host's own IAuthenticator, registered before or after AddApiLite, answers an MCP request as it always did: its user is served, no user is a 401")]
    [InlineData(true, true, 200)]
    [InlineData(false, true, 200)]
    [InlineData(true, false, 401)]
    [InlineData(false, false, 401)]
    public async Task A_host_authenticator_answers_as_before(bool first, bool user, int status)
    {
        var host = ChainHost.Start(_ => { }, host: new Own(user ? "host-user" : null), hostFirst: first, rest: false);

        var reply = await host.Rpc();

        Assert.Equal(status, reply.Status);
    }

    [Fact(DisplayName = "[UC-029] [APIL-146 C4] a host with no IAuthenticator at all is an anonymous MCP caller, as it always was")]
    public async Task No_authenticator_is_an_anonymous_caller()
    {
        var host = ChainHost.Start(_ => { }, rest: false, protectedMcp: false, configureServices: s => s.RemoveAll<IAuthenticator>());

        var reply = await host.Rpc();

        Assert.Equal(200, reply.Status);
    }

    [Fact(DisplayName = "[UC-029] [APIL-146 C4] a host with the facade and no provider on MCP is an anonymous caller: an unprotected MCP host starts and serves")]
    public async Task No_provider_is_an_anonymous_caller()
    {
        var host = ChainHost.Start(_ => { }, rest: false, protectedMcp: false);

        var reply = await host.Rpc();

        Assert.Equal(200, reply.Status);
    }

    private sealed class Own(string? user) : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) => user;
    }
}
