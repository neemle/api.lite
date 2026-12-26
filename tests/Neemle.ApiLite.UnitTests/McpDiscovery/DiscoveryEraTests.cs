using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class DiscoveryEraTests
{
    private static ApiLiteMcpHostRegistration Fixture => DiscoveryFixtureHost.Registration(DiscoveryFixtureHost.Three);

    private static string Refusal =>
        """{"jsonrpc":"2.0","id":null,"error":{"code":-32022,"message":"Unsupported protocol """
        + """version","data":{"supported":["2025-06-18"],"requested":"2026-07-28"}}}""";

    private sealed class Authenticator : IAuthenticator
    {
        public string? Authenticate(Microsoft.AspNetCore.Http.HttpContext ctx) =>
            ctx.Request.Headers.TryGetValue("X-Test-User", out var user) ? user.ToString() : null;
    }

    [Theory(DisplayName = "[UC-041] [APIL-93 AC8] UC-040 S5 is owed to the BA: a modern discover or list on a "
                          + "legacy-only host answers 400 -32022, as UC-041 S9 says, not 404 -32601")]
    [InlineData(DiscoveryRig.Discover)]
    [InlineData(DiscoveryRig.List)]
    public async Task A_legacy_only_host_refuses_the_modern_method(string method)
    {
        await using var rig = await DiscoveryRig.StartAsync(Fixture, McpEras.Legacy);

        var reply = await rig.ModernAsync(method);

        Assert.Equal(400, reply.Status);
        GoldenJson.AssertByteExact(Refusal, reply.Body);
    }

    [Fact(DisplayName = "[UC-041] [APIL-93 AC6] the era default is Both (APIL-104 flipped it): a host that sets no "
                        + "era has modern discover, and initialize keeps its bytes")]
    public async Task The_era_default_is_both()
    {
        Assert.Equal(McpEras.Both, new McpOptions().Eras);
        await using var rig = await DiscoveryRig.StartAsync(Fixture, new McpOptions().Eras);

        var modern = await rig.ModernAsync(DiscoveryRig.Discover);
        var initialize = await rig.LegacyAsync("initialize");

        Assert.Equal(200, modern.Status);
        Assert.Contains("\"supportedVersions\":[\"2026-07-28\",\"2025-06-18\"]", modern.Body, StringComparison.Ordinal);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-06-18","capabilities":{"tools":{}}"""
            + ""","serverInfo":{"name":"pin-server","version":"1.2.3"}}}""",
            initialize.Body);
    }

    [Theory(DisplayName = "[UC-041] [APIL-93 AC6] server/discover is a modern method only: without a modern marker it "
                          + "is the legacy path's unknown method")]
    [InlineData(McpEras.Legacy)]
    [InlineData(McpEras.Both)]
    public async Task Legacy_has_no_discover(McpEras eras)
    {
        await using var rig = await DiscoveryRig.StartAsync(Fixture, eras);

        var reply = await rig.LegacyAsync(DiscoveryRig.Discover);

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":1,"error":{"code":-32601,"message":"Method not found: server/discover"}}""",
            reply.Body);
    }

    [Theory(DisplayName = "[SEC][UC-040] [APIL-93 AC7] discover and list are authenticated like every method: a "
                          + "refused caller gets 401 and nothing of the result, an accepted one the result")]
    [InlineData(DiscoveryRig.Discover, "\"supportedVersions\"")]
    [InlineData(DiscoveryRig.List, "\"tools\"")]
    public async Task A_refused_caller_gets_no_result(string method, string marker)
    {
        await using var host = await LoopbackMcpHost.StartAsync(
            services => services
                .AddApiLite(options => options.Mcp.Eras = McpEras.Both)
                .AddSingleton<IAuthenticator, Authenticator>(),
            app => McpWiringProbe.Isolated(() =>
            {
                ApiLiteRegistry.RegisterMcpHost(Fixture);
                app.MapApiLite();
            }));
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };

        var refused = await PostAsync(client, method, user: null);
        var accepted = await PostAsync(client, method, "44444444-4444-4444-4444-444444444444");

        Assert.Equal((401, """{"error":"Unauthorized"}"""), refused);
        Assert.Equal(200, accepted.Status);
        Assert.Contains(marker, accepted.Body, StringComparison.Ordinal);
    }

    private static async Task<(int Status, string Body)> PostAsync(HttpClient client, string method, string? user)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                ModernMeta.Complete($$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}"}"""), Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Add("MCP-Protocol-Version", DiscoveryRig.ModernVersion);
        request.Headers.Add("Mcp-Method", method);
        if (user is not null) request.Headers.Add("X-Test-User", user);
        using var response = await client.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}
