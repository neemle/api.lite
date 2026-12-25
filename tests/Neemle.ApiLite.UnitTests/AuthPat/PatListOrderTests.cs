using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.PatKit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class PatListOrderTests
{
    private const string Token = "tok-1";
    private const string McpBody = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}";

    private static ChainHost Start(PatLookups lookups, FakeAuthenticationProvider restFirst,
        FakeAuthenticationProvider mcpSecond) => ChainHost.Start(options =>
        {
            options.Auth.Rest.Use(restFirst);
            options.Auth.Rest.Use(PatKit.Provider(lookups));
            options.Auth.Mcp.Use(PatKit.Provider(lookups));
            options.Auth.Mcp.Use(mcpSecond);
        });

    [Fact(DisplayName = "[UC-031] [APIL-135 AC1] the PAT provider listed second on REST and first on MCP "
        + "authenticates a valid token on both surfaces with the delegate's subject")]
    public async Task A_valid_token_works_on_both_surfaces()
    {
        var restFirst = new FakeAuthenticationProvider("first");
        var mcpSecond = new FakeAuthenticationProvider("second");
        var host = Start(PatLookups.Only(Token), restFirst, mcpSecond);

        var rest = await host.Send(ChainHost.ProtectedPath, prepare: Authorize(Token));
        var mcp = await host.Send("/mcp", "POST", "application/json", McpBody, Authorize(Token));

        Assert.Equal(200, rest.Status);
        Assert.Equal("ran:" + Subject, rest.Body);
        Assert.Equal(200, mcp.Status);
        Assert.Equal(Subject, ChainStash.Read(mcp.Context)!.Principal!.Subject);
        Assert.Equal(CredentialKind.Pat, ChainStash.Read(mcp.Context)!.Principal!.CredentialKind);
        Assert.Equal(1, restFirst.Calls);
        Assert.Equal(0, mcpSecond.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC1] an unknown token is a 401 on a protected REST action and on "
        + "MCP, and the provider after the PAT on MCP is not asked")]
    public async Task An_unknown_token_is_a_401_on_both_surfaces()
    {
        var mcpSecond = new FakeAuthenticationProvider("second");
        var host = Start(PatLookups.Only(Token), new FakeAuthenticationProvider("first"), mcpSecond);

        var rest = await host.Send(ChainHost.ProtectedPath, prepare: Authorize("tok-2"));
        var mcp = await host.Send("/mcp", "POST", "application/json", McpBody, Authorize("tok-2"));

        Assert.Equal(401, rest.Status);
        Assert.Equal(401, mcp.Status);
        Assert.Equal(0, mcpSecond.Calls);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC1] a request with no credential is a 401 on a protected REST action "
        + "and an anonymous outcome of the chain on MCP: the PAT provider passes it on")]
    public async Task No_credential_is_left_to_the_chain()
    {
        var host = Start(PatLookups.Only(Token), new FakeAuthenticationProvider("first"),
            new FakeAuthenticationProvider("second"));

        var rest = await host.Send(ChainHost.ProtectedPath);
        var mcp = await host.Send("/mcp", "POST", "application/json", McpBody);

        Assert.Equal(401, rest.Status);
        Assert.Equal(ChainVerdict.Anonymous, ChainStash.Read(mcp.Context)!.Verdict);
    }
}
