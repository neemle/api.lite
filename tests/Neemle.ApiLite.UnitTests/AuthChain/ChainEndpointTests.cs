using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

// APIL-146 AC1, AC2 and the REST half of F1 (routing comments 17741791 and 98f84e7f): which endpoints carry the step,
// which surface's list each resolves to, and a provider that answers before the content-type check.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ChainEndpointTests
{
    private static FakeAuthenticationProvider Fake(string name, params FakeAuthStep[] steps) => new(name, steps);

    // The names of the endpoints that do not carry the marker of an awaited step.
    internal static string[] Unmarked(IEnumerable<RouteEndpoint> endpoints) =>
        [.. endpoints.Where(e => e.Metadata.GetMetadata<AuthChainStep>() is null).Select(e => e.RoutePattern.RawText!)];

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC2] every endpoint a module maps carries the awaited-step marker of the REST surface, whatever its verb or module")]
    public void Every_rest_endpoint_is_marked()
    {
        var host = ChainHost.Start(o => o.Auth.Rest.Use(Fake("a")), mcp: false);
        var generated = host.Endpoints().Where(e => e.RoutePattern.RawText!.StartsWith("/api/", StringComparison.Ordinal)
            || e.RoutePattern.RawText!.StartsWith("/mcp/", StringComparison.Ordinal)).ToArray();

        Assert.Equal(6, generated.Length);
        Assert.Empty(Unmarked(generated));
        Assert.All(generated, e => Assert.Equal(AuthSurface.Rest, e.Metadata.GetMetadata<AuthChainStep>()!.Surface));
        Assert.Contains(generated, e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains("PUT"));
        Assert.Contains(generated, e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains("DELETE"));
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC2] an endpoint registered outside the convention fails the enumeration, and the MCP endpoint carries its own marker")]
    public void An_unmarked_endpoint_fails_the_enumeration()
    {
        var host = ChainHost.Start(o => o.Auth.Use(Fake("a")));
        host.Routes.MapGet("/api/v1/stray", (HttpContext c) => Task.CompletedTask);

        var all = host.Endpoints();

        Assert.Equal(["/api/v1/stray", "/openapi.json"], Unmarked(all).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(AuthSurface.Mcp, host.Endpoint("/mcp").Metadata.GetMetadata<AuthChainStep>()!.Surface);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC1] a host that maps MCP on a custom path and a REST route that begins with the default MCP path each resolve to their own surface's list")]
    public async Task Each_endpoint_resolves_to_its_own_surface()
    {
        var rest = Fake("rest", FakeAuthStep.Authenticated(ChainHost.Principal("rest-user")));
        var mcp = Fake("mcp", FakeAuthStep.Authenticated(ChainHost.Principal("mcp-user")));
        var host = ChainHost.Start(o =>
        {
            o.McpPath = "/rpc";
            o.Auth.Rest.Use(rest);
            o.Auth.Mcp.Use(mcp);
        });

        var lookalike = await host.Send(ChainHost.McpLookalikePath);
        var restCalls = (rest.Calls, mcp.Calls);
        var rpc = await host.Rpc(path: "/rpc");

        Assert.Equal(200, lookalike.Status);
        Assert.Equal("rest-user", host.RanAs);
        Assert.Equal((1, 0), restCalls);
        Assert.Equal(200, rpc.Status);
        Assert.Equal((1, 1), (rest.Calls, mcp.Calls));
        Assert.Equal(AuthSurface.Rest, host.Endpoint(ChainHost.McpLookalikePath).Metadata.GetMetadata<AuthChainStep>()!.Surface);
        Assert.Equal(AuthSurface.Mcp, host.Endpoint("/rpc").Metadata.GetMetadata<AuthChainStep>()!.Surface);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146] the per-surface lists are read once at MapApiLite: a provider added to the options afterwards is not asked")]
    public async Task The_lists_are_a_snapshot()
    {
        var late = Fake("late", FakeAuthStep.Authenticated(ChainHost.Principal("late")));
        var options = (ApiLiteOptions?)null;
        var host = ChainHost.Start(o =>
        {
            options = o;
            o.Auth.Rest.Use(Fake("early", FakeAuthStep.Failed()));
        }, mcp: false);

        options!.Auth.Rest.Use(late);
        var reply = await host.Send(ChainHost.ProtectedPath);

        Assert.Equal(401, reply.Status);
        Assert.Equal(0, late.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 F3] a provider appended to the REST list after MapApiLite is not asked behind an Anonymous first provider: 401, and the late provider is never called")]
    public async Task A_late_rest_provider_is_not_asked()
    {
        var early = Fake("early");
        var late = Fake("late", FakeAuthStep.Authenticated(ChainHost.Principal("late")));
        ApiLiteOptions? options = null;
        var host = ChainHost.Start(o =>
        {
            options = o;
            o.Auth.Rest.Use(early);
        }, mcp: false);

        options!.Auth.Rest.Use(late);
        var reply = await host.Send(ChainHost.ProtectedPath);

        Assert.Equal(401, reply.Status);
        Assert.Equal(0, host.Ran);
        Assert.Equal((1, 0), (early.Calls, late.Calls));
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 F3] a provider appended to the MCP list after MapApiLite is not asked behind an Anonymous first provider: the caller stays anonymous and the late provider is never called")]
    public async Task A_late_mcp_provider_is_not_asked()
    {
        var early = Fake("early");
        var late = Fake("late", FakeAuthStep.Authenticated(ChainHost.Principal("late")));
        ApiLiteOptions? options = null;
        var host = ChainHost.Start(o =>
        {
            options = o;
            o.Auth.Mcp.Use(early);
        }, rest: false);

        options!.Auth.Mcp.Use(late);
        var reply = await host.Rpc();

        Assert.Equal(200, reply.Status);
        Assert.Equal(ChainVerdict.Anonymous, ChainStash.Read(reply.Context)!.Verdict);
        Assert.Equal((1, 0), (early.Calls, late.Calls));
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-146 F1] a protected REST action with a provider and no IAuthenticator of its own answers 401 for a missing or a rejected credential before the content-type check, and the provider is called")]
    [InlineData("missing", null)]
    [InlineData("rejected", null)]
    [InlineData("challenge", "Bearer realm=\"chain\", error=\"invalid_token\"")]
    public async Task A_rest_provider_authenticates_before_the_content_type_check(string credential, string? challenge)
    {
        var provider = Fake("a", credential switch
        {
            "missing" => FakeAuthStep.Anonymous(),
            "rejected" => FakeAuthStep.Failed(),
            _ => FakeAuthStep.Challenge(ChainHost.Bearer("invalid_token")),
        });
        var host = ChainHost.Start(o => o.Auth.Rest.Use(provider), mcp: false);

        var reply = await host.Send(ChainHost.BodyPath, "POST", "text/plain", "not json");

        Assert.Equal(401, reply.Status);
        Assert.Equal(challenge, reply.Challenge);
        Assert.Equal(1, provider.Calls);
        Assert.Equal(0, host.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 F1] with an accepted credential the content-type check follows: 415, and the action does not run")]
    public async Task An_accepted_credential_reaches_the_content_type_check()
    {
        var host = ChainHost.Start(o => o.Auth.Rest.Use(Fake("a", FakeAuthStep.Authenticated(ChainHost.Principal()))), mcp: false);

        var reply = await host.Send(ChainHost.BodyPath, "POST", "text/plain", "not json");
        var json = await host.Send(ChainHost.BodyPath, "POST", "application/json", "{}");

        Assert.Equal(415, reply.Status);
        Assert.Equal(200, json.Status);
        Assert.Equal(1, host.Ran);
    }

    [Fact(DisplayName = "[UC-029] [APIL-146] the OpenAPI document is served without the step: no provider is asked for it")]
    public async Task The_document_is_outside_the_step()
    {
        var provider = Fake("a", FakeAuthStep.Failed());
        var host = ChainHost.Start(o => o.Auth.Rest.Use(provider), mcp: false);

        var reply = await host.Send("/openapi.json");

        Assert.Equal(200, reply.Status);
        Assert.Equal(0, provider.Calls);
    }

    [Fact(DisplayName = "[UC-029] [APIL-146 C5] the routes of a mapped host read as they did before the group: the same raw text, one data source for the module endpoints")]
    public void The_route_text_is_unchanged()
    {
        var host = ChainHost.Start(o => o.Auth.Use(Fake("a")));

        var raw = host.Endpoints().Select(e => e.RoutePattern.RawText!).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(
            [
                "/api/v1/chain/body", "/api/v1/chain/open", "/api/v1/chain/protected", "/api/v1/second/delete",
                "/api/v1/second/put", "/mcp", "/mcp/things", "/openapi.json",
            ],
            raw);
    }
}
