using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class McpResourceMetadataNoAudienceCheckTests
{
    private const string Call =
        """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"guarded","arguments":{}}}""";

    [Theory(DisplayName = "[SEC][UC-033] [APIL-139 AC16f] a principal whose audience is another resource runs a "
        + "guarded tool, on a provider marked AsResourceServer() and on an unmarked one")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Another_audience_is_accepted(bool resourceServer)
    {
        var principal = new AuthPrincipal("11111111-1111-1111-1111-111111111111", "only", CredentialKind.Bearer)
        {
            Audiences = ["https://other.example/mcp"],
        };

        var (status, body) = await Send(AuthResult.Authenticated(principal), resourceServer);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("\"text\":\"guarded ran\"", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-033] [APIL-139 AC16f] the same guarded tool refuses a caller with no principal")]
    public async Task The_tool_is_guarded()
    {
        var (status, body) = await Send(AuthResult.Anonymous(), resourceServer: true);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Unauthorized", body, StringComparison.Ordinal);
        Assert.DoesNotContain("guarded ran", body, StringComparison.Ordinal);
    }

    private static async Task<(HttpStatusCode Status, string Body)> Send(AuthResult answer, bool resourceServer)
    {
        await using var host = await MetadataHost.Start(
            o => o.Auth.Mcp.Use(
                MetadataHost.Provider("oauth2", answer), p => { if (resourceServer) p.AsResourceServer(); }),
            mcpHost: new ApiLiteMcpHostRegistration("apil139", nameof(GuardedHost), _ => new GuardedHost()));
        using var client = MetadataHost.Client(host);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(Call, Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "issued-for-another-resource");

        using var response = await client.SendAsync(request);

        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private sealed class GuardedHost : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue => [new McpToolSpec("guarded", "A guarded tool", [])];

        protected override bool RequiresAuthentication(string tool) => true;

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId,
            System.Text.Json.JsonElement arguments) =>
            Task.FromResult(McpWire.ToolText(id, "guarded ran"));
    }
}
