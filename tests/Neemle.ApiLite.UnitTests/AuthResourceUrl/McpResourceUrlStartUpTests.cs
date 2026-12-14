using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class McpResourceUrlStartUpTests
{
    private const string Secret = "sentinel-password-5f1c";

    [Theory(DisplayName = "[SEC][UC-032] [APIL-158 AC2] the host refuses to start, naming PublicBaseUrl "
        + "and the reason")]
    [InlineData(null, "is missing")]
    [InlineData("", "is missing")]
    [InlineData("   ", "is missing")]
    [InlineData("/api", "is not an absolute http or https URL")]
    [InlineData("//api.example", "is not an absolute http or https URL")]
    [InlineData("api.example", "is not an absolute http or https URL")]
    [InlineData("localhost:5000", "is not an absolute http or https URL")]
    [InlineData("ftp://localhost", "is not an absolute http or https URL")]
    [InlineData("https://api.example:99999", "is not an absolute http or https URL")]
    [InlineData("http://api.example", "uses http on a host other than localhost, 127.0.0.1 and [::1]")]
    [InlineData("http://localhost.example", "uses http on a host other than")]
    [InlineData("http://loopback", "uses http on a host other than")]
    [InlineData("https://user:" + Secret + "@api.example", "carries userinfo")]
    [InlineData("http://localhost:80@api.example", "carries userinfo")]
    [InlineData("https://api.example?tab=1", "carries a query")]
    [InlineData("https://api.example?", "carries a query")]
    [InlineData("https://api.example#top", "carries a fragment")]
    [InlineData("https://api.example#", "carries a fragment")]
    [InlineData(" http://api.example ", "uses http on a host other than")]
    [InlineData("https://api.example/my%20app", "has a path")]
    [InlineData("https://api.example/a//b", "has a path")]
    [InlineData("https://api.example/преф", "has a path")]
    [InlineData("https://api.example/a;b", "has a path")]
    [InlineData("https://api.example/a;" + Secret, "has a path")]
    [InlineData("https://приклад.укр", "has a non-ASCII host")]
    public void Refused_base_urls(string? publicBaseUrl, string reason)
    {
        var (thrown, routes) = Start(publicBaseUrl, o => o.Auth.Mcp.Use(Provider("oauth2")));

        var refused = Assert.IsType<InvalidOperationException>(thrown);
        Assert.Contains("ApiLiteOptions.PublicBaseUrl " + reason, refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, refused.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("/mcp", Mapped(routes));
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-158 AC2] https anywhere, and http on localhost, 127.0.0.1 "
        + "and [::1], start")]
    [InlineData("https://api.example")]
    [InlineData("http://localhost:5000")]
    [InlineData("http://127.0.0.1")]
    [InlineData("http://[::1]:8080")]
    public void Accepted_base_urls(string publicBaseUrl)
    {
        var (thrown, routes) = Start(publicBaseUrl, o => o.Auth.Mcp.Use(Provider("oauth2")));

        Assert.Null(thrown);
        Assert.Contains("/mcp", Mapped(routes));
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-158 AC1] whitespace around PublicBaseUrl is ignored, on a "
        + "loopback http URL too")]
    [InlineData("http://localhost ", "http://localhost/mcp")]
    [InlineData("http://localhost\n", "http://localhost/mcp")]
    [InlineData(" http://127.0.0.1", "http://127.0.0.1/mcp")]
    [InlineData("http://[::1]\r\n", "http://[::1]/mcp")]
    public void Surrounding_whitespace_is_ignored(string publicBaseUrl, string resource)
    {
        var (thrown, routes) = Start(publicBaseUrl, o => o.Auth.Mcp.Use(Provider("oauth2")));

        Assert.Null(thrown);
        Assert.Contains("/mcp", Mapped(routes));
        Assert.Equal(resource, McpResourceUrls.Of(new ApiLiteOptions { PublicBaseUrl = publicBaseUrl }).Resource);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-158 AC2] a McpPath that cannot appear unchanged in the URL stops "
        + "the host, which names McpPath and not its value")]
    [InlineData("/мцп")]
    [InlineData("/a\"b")]
    [InlineData("/a\tb")]
    [InlineData("/a\r\nb")]
    [InlineData("/my mcp")]
    [InlineData("/mcp ")]
    [InlineData("/mcp%20x")]
    [InlineData("/a#b")]
    [InlineData("/a?b")]
    [InlineData("/{id}/mcp")]
    [InlineData("~/mcp")]
    [InlineData("/a//b")]
    [InlineData("/a/../mcp")]
    [InlineData("/./mcp")]
    public void Refused_mcp_paths(string mcpPath)
    {
        var (thrown, routes) = Start("https://api.example", o =>
        {
            o.McpPath = mcpPath;
            o.Auth.Mcp.Use(Provider("oauth2"));
        });

        var refused = Assert.IsType<InvalidOperationException>(thrown);
        Assert.Contains("ApiLiteOptions.McpPath cannot appear", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(mcpPath, refused.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(mcpPath, Mapped(routes));
    }

    [Fact(DisplayName = "[SEC][UC-032] [APIL-158] a host that needs no resource URL keeps a McpPath the URL "
        + "could not carry")]
    public void An_unneeded_url_leaves_the_path_alone()
    {
        var (thrown, routes) = Start(null, o =>
        {
            o.McpPath = "/my mcp";
            o.Auth.Mcp.Use(Provider("bearer"));
        });

        Assert.Null(thrown);
        Assert.Contains("/my mcp", Mapped(routes));
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-158] any MCP provider that needs the resource URL makes "
        + "PublicBaseUrl required")]
    [InlineData("oauth2", false)]
    [InlineData("openIdConnect", false)]
    [InlineData("bearer+metadata", false)]
    [InlineData("apiKey+metadata", false)]
    [InlineData("bearer", true)]
    public void A_needing_provider_requires_it(string kind, bool resourceServer)
    {
        var (thrown, _) = Start(null, o => o.Auth.Mcp
            .Use(Provider("bearer", "first"))
            .Use(Provider("apiKey", "second"))
            .Use(Provider(kind, "third"), p => { if (resourceServer) p.AsResourceServer(); }));

        var refused = Assert.IsType<InvalidOperationException>(thrown);
        Assert.Contains("ApiLiteOptions.PublicBaseUrl is missing", refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-032] [APIL-158] MCP providers without metadata or marker, and REST oauth2, "
        + "never read it")]
    public void Nothing_needs_it()
    {
        var (thrown, routes) = Start("not a url", o =>
        {
            o.Auth.Rest.Use(Provider("oauth2"));
            o.Auth.Mcp
                .Use(Provider("bearer", "first"))
                .Use(Provider("apiKey", "second"))
                .Use(Provider("bearer", "third"));
        });

        Assert.Null(thrown);
        Assert.Contains("/mcp", Mapped(routes));
    }

    [Fact(DisplayName = "[SEC][UC-032] [APIL-158] a host with only an IAuthenticator starts without PublicBaseUrl")]
    public void A_legacy_host_starts()
    {
        var (thrown, routes) = Start(null, _ => { }, typeof(IAuthenticator));

        Assert.Null(thrown);
        Assert.Contains("/mcp", Mapped(routes));
    }

    [Fact(DisplayName = "[SEC][UC-032] [APIL-158] with no MCP host there is no resource to name, so nothing "
        + "is refused")]
    public void No_mcp_host_needs_nothing()
    {
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module("asm"));
            var routes = Build(o => o.Auth.Mcp.Use(Provider("oauth2"), p => p.AsResourceServer()));

            routes.MapApiLite();

            Assert.DoesNotContain("/mcp", Mapped(routes));
        });
    }

    private static (Exception? Thrown, Routes Routes) Start(
        string? publicBaseUrl, Action<ApiLiteOptions> configure, params Type[] registered)
    {
        Exception? thrown = null;
        Routes routes = null!;
        Isolated(() =>
        {
            ApiLiteRegistry.RegisterMcpHost(ProviderHarness.Host("asm"));
            routes = Build(
                o =>
                {
                    o.PublicBaseUrl = publicBaseUrl;
                    configure(o);
                },
                registered);
            thrown = Record.Exception(() => routes.MapApiLite());
        });
        return (thrown, routes);
    }

    private static string[] Mapped(Routes routes) =>
        [.. routes.DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
            .Select(e => e.RoutePattern.RawText!)];

    private static DescribedProvider Provider(string kind, string name = "only") => new(name, kind switch
    {
        "oauth2" => new AuthSchemeDescriptor(name, OpenApiSecuritySchemeObject.OAuth2([new OAuthFlow(
            OAuthFlowKind.ClientCredentials, null, "https://as.example/token", new Dictionary<string, string>())])),
        "openIdConnect" => new AuthSchemeDescriptor(
            name, OpenApiSecuritySchemeObject.OpenIdConnect("https://as.example/openid")),
        "bearer+metadata" => new AuthSchemeDescriptor(name, OpenApiSecuritySchemeObject.Http("bearer"))
        {
            ResourceMetadata = new ResourceMetadata(),
        },
        "apiKey+metadata" => new AuthSchemeDescriptor(
            name, OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Header, "X-Key"))
        {
            ResourceMetadata = new ResourceMetadata(),
        },
        "apiKey" => new AuthSchemeDescriptor(
            name, OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Header, "X-Key")),
        _ => new AuthSchemeDescriptor(name, OpenApiSecuritySchemeObject.Http("bearer")),
    });

    private sealed class DescribedProvider(string name, AuthSchemeDescriptor descriptor) : IAuthenticationProvider
    {
        public string Name => name;

        public AuthSchemeDescriptor Descriptor => descriptor;

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken) =>
            Task.FromResult(AuthResult.Anonymous());
    }
}
