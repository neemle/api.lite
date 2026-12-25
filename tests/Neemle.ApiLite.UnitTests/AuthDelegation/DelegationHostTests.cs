using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.DelegationKit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class DelegationHostTests
{
    private readonly FakeSchemeScripts scripts = new();

    [Fact(DisplayName = "[UC-031] a protected REST action and a protected MCP tool authenticate with the sub as the "
        + "subject and the scopes of the scope claim")]
    public async Task Both_surfaces_authenticate()
    {
        scripts.Signs(Jwt, ("sub", User), ("scope", "read write"));
        var host = Start(options => options.Auth.Use(Provider()));

        var rest = await Rest(host);
        var (tool, answer) = await Tool(host, "mixed.perm");

        Assert.Equal((200, "ran:" + User), (rest.Status, rest.Body));
        Assert.False(answer.IsError);
        Assert.Equal(1, McpSecurityFixtures.Ran);
        Assert.Equal([User + "|items.write|"], McpSecurityFixtures.Asked);
        foreach (var reply in new[] { rest, tool })
        {
            var principal = ChainStash.Read(reply.Context)!.Principal!;
            Assert.Equal((User, "jwtBearer"), (principal.Subject, principal.Scheme));
            Assert.Equal(["read", "write"], principal.Scopes);
        }
    }

    [Fact(DisplayName = "[SEC][UC-031] a failing handler is 401 on both surfaces: nothing runs, no challenge is sent "
        + "and the handler is never asked to challenge")]
    public async Task A_failing_handler_is_401()
    {
        scripts.On(Jwt, AuthenticateResult.Fail("rejected"));
        var host = Start(options => options.Auth.Use(Provider()));

        var rest = await Rest(host);
        var (tool, _) = await Tool(host, "open.ping");

        Assert.Equal((401, 401), (rest.Status, tool.Status));
        Assert.Equal((null, null), (rest.Challenge, tool.Challenge));
        Assert.Equal((0, 0, 0), (host.Ran, McpSecurityFixtures.Ran, scripts.Challenges));
    }

    [Fact(DisplayName = "[SEC][UC-031] no result passes to the next provider")]
    public async Task No_result_asks_the_next_provider()
    {
        var next = Next();
        var host = Start(options => options.Auth.Use(Provider()).Use(next));

        var reply = await Rest(host);

        Assert.Equal((200, "ran:" + Other), (reply.Status, reply.Body));
        Assert.Equal((1, 1), (scripts.Calls(Jwt), next.Calls));
    }

    [Fact(DisplayName = "[SEC][UC-031] no result with no provider left is 401 for a protected action and an anonymous "
        + "caller for an unprotected tool")]
    public async Task No_result_with_none_left_is_anonymous()
    {
        var host = Start(options => options.Auth.Use(Provider()));

        var rest = await Rest(host);
        var (_, open) = await Tool(host, "open.ping");
        var (_, guarded) = await Tool(host, "mixed.auth");

        Assert.Equal(401, rest.Status);
        Assert.False(open.IsError);
        Assert.Equal((true, "Unauthorized"), (guarded.IsError, guarded.Text));
        Assert.Equal((0, 1), (host.Ran, McpSecurityFixtures.Ran));
    }

    [Fact(DisplayName = "[SEC][UC-031] a failure ends the walk in list order: a later bearer provider is never asked")]
    public async Task A_failure_is_terminal()
    {
        scripts.On(Jwt, AuthenticateResult.Fail("rejected")).Signs(Oidc, ("sub", Other));
        var next = Next();
        var host = Start(options => options.Auth.Use(Provider()).Use(Provider(Oidc, name: "oidc")).Use(next));

        var reply = await Rest(host);

        Assert.Equal(401, reply.Status);
        Assert.Equal((0, 0, 0), (scripts.Calls(Oidc), next.Calls, host.Ran));
    }

    [Fact(DisplayName = "[UC-031] jwt on REST and oidc on MCP authenticate independently of each other")]
    public async Task Two_schemes_are_independent()
    {
        scripts.Signs(Jwt, ("sub", User)).Signs(Oidc, ("sub", Other));
        var host = Start(options =>
        {
            options.Auth.Rest.Use(Provider());
            options.Auth.Mcp.Use(Provider(Oidc, name: "oidc"));
        });

        var rest = await Rest(host);
        var (tool, _) = await Tool(host, "mixed.auth");

        Assert.Equal(User, ChainStash.Read(rest.Context)!.Principal!.Subject);
        Assert.Equal(Other, ChainStash.Read(tool.Context)!.Principal!.Subject);
        Assert.Equal((1, 1), (scripts.Calls(Jwt), scripts.Calls(Oidc)));

        scripts.On(Jwt, AuthenticateResult.Fail("rejected"));
        var refused = await Rest(host);
        var (_, served) = await Tool(host, "mixed.auth");

        Assert.Equal(401, refused.Status);
        Assert.False(served.IsError);
    }

    private ChainHost Start(Action<ApiLiteOptions> options)
    {
        McpSecurityFixtures.Reset();
        return ChainHost.Start(
            options, mcpHost: McpSecurityHarness.DeclaredFixture.Registration,
            configureServices: services => scripts.AddTo(services, Jwt, Oidc)
                .AddSingleton<IAuthorizer, McpSecurityFixtures.Authorizer>()
                .AddSingleton<McpSecurityFixtures.DeclaredAccess>()
                .AddSingleton<McpSecurityFixtures.DeclaredAudit>()
                .AddSingleton<IAdmissionStage, McpSecurityFixtures.Stage>());
    }

    private static FakeAuthenticationProvider Next() =>
        new("next", FakeAuthStep.Authenticated(new AuthPrincipal(Other, "next", CredentialKind.Bearer)));

    private static async Task<ChainReply> Send(ChainHost host, string path, string method, string body)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await host.Send(
            path, method, "application/json", body, context => context.RequestServices = scope.ServiceProvider);
    }

    private static Task<ChainReply> Rest(ChainHost host) => Send(host, ChainHost.ProtectedPath, "GET", "");

    private static async Task<(ChainReply Reply, McpSecurityHarness.Answer Answer)> Tool(ChainHost host, string tool)
    {
        var body = "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool
            + "\",\"arguments\":{}}}";
        var reply = await Send(host, "/mcp", "POST", body);
        var answer = reply.Status == 200
            ? McpSecurityHarness.Read(reply.Body)
            : new McpSecurityHarness.Answer(true, reply.Body, null, reply.Body);
        return (reply, answer);
    }
}
