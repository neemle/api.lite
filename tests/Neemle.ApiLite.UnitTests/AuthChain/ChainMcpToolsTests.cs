using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-146 AC9: the tools of the generated security fixture (APIL-27) behind the provider chain. With every provider
// Anonymous the caller is anonymous: an unprotected tool answers, a protected one is refused by the wrapper exactly as
// it is for a call with no credential.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class ChainMcpToolsTests
{
    private const string User = "11111111-1111-1111-1111-111111111111";

    private static (McpSecurityHarness.Answer Answer, int Status) Call(string tool, params IAuthenticationProvider[] providers)
    {
        McpSecurityFixtures.Reset();
        var host = ChainHost.Start(
            o =>
            {
                foreach (var provider in providers) o.Auth.Mcp.Use(provider);
            },
            rest: false, mcpHost: McpSecurityHarness.DeclaredFixture.Registration,
            configureServices: s => s
                .AddSingleton<IAuthorizer, McpSecurityFixtures.Authorizer>()
                .AddSingleton<McpSecurityFixtures.DeclaredAccess>()
                .AddSingleton<McpSecurityFixtures.DeclaredAudit>()
                .AddSingleton<IAdmissionStage, McpSecurityFixtures.Stage>());
        var body = "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":{}}}";

        var reply = host.Send("/mcp", "POST", "application/json", body).GetAwaiter().GetResult();

        return (reply.Status == 200 ? McpSecurityHarness.Read(reply.Body) : new McpSecurityHarness.Answer(true, reply.Body, null, reply.Body), reply.Status);
    }

    private static FakeAuthenticationProvider Fake(params FakeAuthStep[] steps) => new("a", steps);

    [Theory(DisplayName = "[SEC][UC-029] [APIL-146 AC9] [OQ-009] [OQ-019.10] with every provider Anonymous an unprotected tool answers normally")]
    [InlineData("open.ping")]
    [InlineData("mixed.public")]
    public void An_unprotected_tool_is_served_to_the_anonymous_caller(string tool)
    {
        var (answer, status) = Call(tool, Fake());

        Assert.Equal(200, status);
        Assert.False(answer.IsError);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-146 AC9] [OQ-009] [OQ-019.10] with every provider Anonymous a protected tool is refused by the wrapper exactly as a call with no credential is, and its action does not run")]
    [InlineData("mixed.auth")]
    [InlineData("mixed.current")]
    [InlineData("class.a")]
    public void A_protected_tool_is_refused_to_the_anonymous_caller(string tool)
    {
        var (answer, status) = Call(tool, Fake());
        var baseline = McpSecurityHarness.CallOn(McpSecurityHarness.DeclaredFixture, tool, "{}", caller: null);

        Assert.Equal(200, status);
        Assert.True(answer.IsError);
        Assert.Equal(baseline.IsError, answer.IsError);
        Assert.Equal(baseline.Text, answer.Text);
        Assert.Equal(baseline.Kind, answer.Kind);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-146 AC9] with an authenticated provider both the unprotected and the protected tool run, for the user the provider named")]
    [InlineData("open.ping")]
    [InlineData("mixed.auth")]
    public void An_authenticated_caller_is_served(string tool)
    {
        var (answer, status) = Call(tool, Fake(FakeAuthStep.Authenticated(ChainHost.Principal(User))));

        Assert.Equal(200, status);
        Assert.False(answer.IsError);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC5] with a failed provider no tool runs: the request is 401 before the router")]
    public void A_failed_provider_runs_no_tool()
    {
        var (answer, status) = Call("open.ping", Fake(FakeAuthStep.Failed()));

        Assert.Equal(401, status);
        Assert.True(answer.IsError);
        Assert.Equal(0, McpSecurityFixtures.Ran);
        Assert.Contains("Unauthorized", answer.Text, StringComparison.Ordinal);
    }
}
