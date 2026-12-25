using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class McpResourceMetadataStartedHostTests
{
    private const string Golden =
        """{"resource":"https://api.example/mcp","authorization_servers":["https://as.example"],"""
        + """
        "scopes_supported":["read","write"],"bearer_methods_supported":["header"]}
        """;

    [Fact(DisplayName = "[UC-032] [APIL-139 AC1] a real GET answers the golden document, application/json, public "
        + "with a positive max-age")]
    public async Task A_real_get()
    {
        await using var host = await OAuth();
        using var client = MetadataHost.Client(host);

        using var response = await client.GetAsync(MetadataHost.WellKnown);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.ToString());
        Assert.True(response.Headers.CacheControl!.Public);
        Assert.True(response.Headers.CacheControl.MaxAge > TimeSpan.Zero);
        Assert.Equal(Golden, await response.Content.ReadAsStringAsync());
    }

    [Fact(DisplayName = "[SEC][UC-032] [APIL-139 AC3] a real forged Host and X-Forwarded-Host leave resource as it is")]
    public async Task A_forged_host_header()
    {
        await using var host = await OAuth();
        using var client = MetadataHost.Client(host);
        using var request = new HttpRequestMessage(HttpMethod.Get, MetadataHost.WellKnown);
        request.Headers.Host = "evil.example";
        request.Headers.Add("X-Forwarded-Host", "evil.example");
        request.Headers.Add("X-Forwarded-Proto", "http");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Golden, await response.Content.ReadAsStringAsync());
    }

    [Theory(DisplayName = "[SEC][UC-033] [APIL-139 AC4] every MCP era serves the same bytes to an anonymous caller")]
    [InlineData(McpEras.Legacy)]
    [InlineData(McpEras.Modern)]
    [InlineData(McpEras.Both)]
    public async Task Every_era_serves_the_same_bytes(McpEras eras)
    {
        await using var host = await MetadataHost.Start(o =>
        {
            o.Mcp.Eras = eras;
            o.Auth.Mcp.Use(MetadataHost.Provider("oauth2"));
        });
        using var client = MetadataHost.Client(host);

        using var response = await client.GetAsync(MetadataHost.WellKnown);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(Golden), await response.Content.ReadAsByteArrayAsync());
    }

    [Fact(DisplayName = "[SEC][UC-033] [APIL-139 AC4] a host FallbackPolicy that denies everyone does not challenge "
        + "the document")]
    public async Task A_fallback_policy_does_not_apply()
    {
        await using var host = await MetadataHost.Start(
            o => o.Auth.Mcp.Use(MetadataHost.Provider("oauth2")),
            after: app => app.MapGet("/control", () => "open"),
            services: s => s.AddAuthorization(o => o.FallbackPolicy =
                new AuthorizationPolicyBuilder().RequireAssertion(_ => false).Build()));
        using var client = MetadataHost.Client(host);

        using var control = await client.GetAsync("/control");
        using var response = await client.GetAsync(MetadataHost.WellKnown);

        Assert.NotEqual(HttpStatusCode.OK, control.StatusCode);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-139 AC7] on a serving host POST and HEAD answer 405 with Allow: GET")]
    [InlineData("POST")]
    [InlineData("HEAD")]
    public async Task Other_methods_are_not_allowed(string method)
    {
        await using var host = await OAuth();
        using var client = MetadataHost.Client(host);
        using var request = new HttpRequestMessage(new HttpMethod(method), MetadataHost.WellKnown);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(["GET"], response.Content.Headers.Allow);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-139 AC7] a trailing slash, another MCP path and an unrelated "
        + "well-known path answer 404")]
    [InlineData("/.well-known/oauth-protected-resource/tools/mcp/")]
    [InlineData("/.well-known/oauth-protected-resource/mcp")]
    [InlineData("/.well-known/oauth-protected-resource")]
    [InlineData("/.well-known/openid-configuration")]
    public async Task Other_paths_are_not_found(string path)
    {
        await using var host = await MetadataHost.Start(o =>
        {
            o.McpPath = "/tools/mcp";
            o.Auth.Mcp.Use(MetadataHost.Provider("oauth2"));
        });
        using var client = MetadataHost.Client(host);

        using var served = await client.GetAsync("/.well-known/oauth-protected-resource/tools/mcp");
        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-139 AC2 AC7] a host with no qualifying MCP provider answers 404 on the "
        + "well-known path and each path near it")]
    [InlineData("apiKey", false)]
    [InlineData("bearer", false)]
    [InlineData("bearer", true)]
    public async Task No_qualifying_provider_no_document(string kind, bool resourceServer)
    {
        await using var host = await MetadataHost.Start(o => o.Auth.Mcp.Use(
            MetadataHost.Provider(kind), p => { if (resourceServer) p.AsResourceServer(); }));
        using var client = MetadataHost.Client(host);
        (string Method, string Path)[] requests =
        [
            ("GET", MetadataHost.WellKnown), ("POST", MetadataHost.WellKnown), ("HEAD", MetadataHost.WellKnown),
            ("GET", MetadataHost.WellKnown + "/"), ("GET", "/.well-known/oauth-protected-resource"),
            ("GET", "/.well-known/oauth-protected-resource/tools/mcp"), ("GET", "/.well-known/openid-configuration"),
        ];

        var answers = new List<string>();
        foreach (var (method, path) in requests)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            using var response = await client.SendAsync(request);
            answers.Add($"{method} {path} {(int)response.StatusCode}");
        }

        Assert.Equal(requests.Select(r => $"{r.Method} {r.Path} 404"), answers);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-139 AC15] a PublicBaseUrl prefix is part of the path and of resource, "
        + "with and without UsePathBase")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_path_prefix(bool pathBase)
    {
        await using var host = await MetadataHost.Start(
            o =>
            {
                o.PublicBaseUrl = "https://api.example/prefix";
                o.Auth.Mcp.Use(MetadataHost.Provider("bearer+metadata"));
            },
            before: app =>
            {
                if (!pathBase) return;
                app.UsePathBase("/prefix");
                app.UseRouting();
            });
        using var client = MetadataHost.Client(host);
        using var content = new StringContent(
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""",
            System.Text.Encoding.UTF8, "application/json");

        using var response = await client.GetAsync("/.well-known/oauth-protected-resource/prefix/mcp");
        using var unprefixed = await client.GetAsync(MetadataHost.WellKnown);
        using var underBase = await client.PostAsync("/prefix/mcp", content);

        Assert.Equal(
            """{"resource":"https://api.example/prefix/mcp","bearer_methods_supported":["header"]}""",
            await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, unprefixed.StatusCode);
        Assert.Equal(pathBase ? HttpStatusCode.OK : HttpStatusCode.NotFound, underBase.StatusCode);
    }

    private static Task<LoopbackMcpHost> OAuth() =>
        MetadataHost.Start(o => o.Auth.Mcp.Use(MetadataHost.Provider("oauth2")));
}
