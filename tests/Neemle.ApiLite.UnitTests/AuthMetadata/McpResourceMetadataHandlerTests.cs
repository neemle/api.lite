using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.MetadataProviders;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class McpResourceMetadataHandlerTests
{
    private const string Path = "/.well-known/oauth-protected-resource/mcp";

    [Fact(DisplayName = "[UC-032] [APIL-139 AC1] the answer is 200 application/json with a public, positive max-age "
        + "Cache-Control and its length")]
    public async Task The_headers()
    {
        var reply = await Start(Provider(OAuth2())).Send(Path);

        var headers = reply.Context.Response.Headers;
        Assert.Equal(200, reply.Status);
        Assert.Equal("application/json", reply.Context.Response.ContentType);
        Assert.Equal("public, max-age=3600", headers.CacheControl.ToString());
        Assert.Equal(Encoding.UTF8.GetByteCount(reply.Body), reply.Context.Response.ContentLength);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-139 AC3] a forged Host or X-Forwarded-Host does not change resource")]
    [InlineData("evil.example", null)]
    [InlineData("api.example", "evil.example")]
    [InlineData("evil.example:8443", "other.example")]
    public async Task A_forged_host_changes_nothing(string host, string? forwarded)
    {
        var chain = Start(Provider(OAuth2()));

        var reply = await chain.Send(Path, prepare: context =>
        {
            context.Request.Scheme = "http";
            context.Request.Host = new HostString(host);
            if (forwarded is not null) context.Request.Headers["X-Forwarded-Host"] = forwarded;
        });

        var expected = McpResourceUrls.Of(chain.Services.GetRequiredService<ApiLiteOptions>()).Resource;
        using var document = JsonDocument.Parse(reply.Body);
        Assert.Equal("https://api.example/mcp", expected);
        Assert.Equal(expected, document.RootElement.GetProperty("resource").GetString());
        Assert.DoesNotContain("example:8443", reply.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("evil", reply.Body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-032] [APIL-139 AC7] the path with a trailing slash answers 404 with no body")]
    public async Task A_trailing_slash_is_not_found()
    {
        var reply = await Start(Provider(OAuth2())).Send(Path, prepare: c => c.Request.Path = Path + "/");

        Assert.Equal(404, reply.Status);
        Assert.Empty(reply.Body);
        Assert.Empty(reply.Context.Response.Headers.CacheControl.ToString());
    }

    [Fact(DisplayName = "[SEC][UC-033] [APIL-139 AC4] the route is anonymous and runs no provider")]
    public async Task The_route_is_anonymous()
    {
        var provider = Provider(OAuth2());
        var host = Start(provider);

        var reply = await host.Send(Path, prepare: c => c.Request.Headers.Authorization = "Bearer anything");

        var metadata = host.Endpoint(Path).Metadata;
        Assert.Equal(200, reply.Status);
        Assert.Equal(0, provider.Calls);
        Assert.NotNull(metadata.GetMetadata<IAllowAnonymous>());
        Assert.Null(metadata.GetMetadata<AuthChainStep>());
    }

    private static ChainHost Start(IAuthenticationProvider provider) => ChainHost.Start(
        o =>
        {
            o.PublicBaseUrl = "https://api.example";
            o.Auth.Mcp.Use(provider);
        },
        rest: false);
}
