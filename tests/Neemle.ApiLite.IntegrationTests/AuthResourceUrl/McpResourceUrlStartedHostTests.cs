using System.Net;
using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class McpResourceUrlStartedHostTests
{
    private const string Initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""";

    [Theory(DisplayName = "[SEC][UC-032] [APIL-158 AC1] a started host with an oauth2 MCP provider serves /mcp and "
        + "its options give the canonical URLs")]
    [InlineData("https://API.Example:443", "/mcp", "https://api.example/mcp",
        "https://api.example/.well-known/oauth-protected-resource/mcp")]
    [InlineData("http://[::1]:5000", "/tools/mcp", "http://[::1]:5000/tools/mcp",
        "http://[::1]:5000/.well-known/oauth-protected-resource/tools/mcp")]
    [InlineData("http://localhost/", "/", "http://localhost",
        "http://localhost/.well-known/oauth-protected-resource")]
    [InlineData("https://api.example/prefix", "/mcp", "https://api.example/prefix/mcp",
        "https://api.example/.well-known/oauth-protected-resource/prefix/mcp")]
    [InlineData("http://localhost ", "/v1.0/my-mcp_x~y", "http://localhost/v1.0/my-mcp_x~y",
        "http://localhost/.well-known/oauth-protected-resource/v1.0/my-mcp_x~y")]
    public async Task A_started_host_enables_the_feature(
        string publicBaseUrl, string mcpPath, string resource, string metadataUrl)
    {
        await using var host = await Start(publicBaseUrl, o =>
        {
            o.McpPath = mcpPath;
            o.Auth.Mcp.Use(Provider("oauth2"));
        });
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
        using var content = new StringContent(Initialize, Encoding.UTF8, "application/json");

        using var response = await client.PostAsync(mcpPath, content);
        var urls = McpResourceUrls.Of(host.Services.GetRequiredService<ApiLiteOptions>());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(resource, urls.Resource);
        Assert.Equal(metadataUrl, urls.MetadataUrl);
        Assert.Equal(new Uri(metadataUrl).AbsolutePath, urls.MetadataPath);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-158 AC2] a host with a bad PublicBaseUrl refuses to start and says why")]
    [InlineData(null, "is missing")]
    [InlineData("https://api.example:99999", "is not an absolute http or https URL")]
    [InlineData("ftp://api.example", "is not an absolute http or https URL")]
    [InlineData("http://api.example", "uses http on a host other than localhost, 127.0.0.1 and [::1]")]
    [InlineData("https://user@api.example", "carries userinfo")]
    [InlineData("https://api.example?tab=1", "carries a query")]
    [InlineData("https://api.example#top", "carries a fragment")]
    [InlineData("https://api.example/a;b", "has a path")]
    [InlineData("https://приклад.укр", "has a non-ASCII host")]
    public async Task A_started_host_refuses(string? publicBaseUrl, string reason)
    {
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Start(publicBaseUrl, o => o.Auth.Mcp.Use(Provider("oauth2"))));

        Assert.Contains("ApiLiteOptions.PublicBaseUrl " + reason, refused.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-158 AC2] a host with a McpPath the URL cannot carry refuses to start")]
    [InlineData("~/mcp")]
    [InlineData("/a//b")]
    [InlineData("/./mcp")]
    [InlineData("/a/../mcp")]
    public async Task A_started_host_refuses_a_mcp_path(string mcpPath)
    {
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => Start(
            "https://api.example",
            o =>
            {
                o.McpPath = mcpPath;
                o.Auth.Mcp.Use(Provider("oauth2"));
            }));

        Assert.Contains("ApiLiteOptions.McpPath cannot appear", refused.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-158] each kind of MCP provider that needs the resource URL stops a "
        + "host without one")]
    [InlineData("openIdConnect", false)]
    [InlineData("bearer+metadata", false)]
    [InlineData("bearer", true)]
    public async Task A_needing_provider_stops_the_host(string kind, bool resourceServer)
    {
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => Start(
            null, o => o.Auth.Mcp.Use(Provider(kind), p => { if (resourceServer) p.AsResourceServer(); })));

        Assert.Contains("ApiLiteOptions.PublicBaseUrl is missing", refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-032] [APIL-158] a host whose MCP provider is a plain bearer starts without "
        + "PublicBaseUrl")]
    public async Task A_plain_provider_needs_nothing()
    {
        await using var host = await Start(null, o => o.Auth.Mcp.Use(Provider("bearer")));

        Assert.NotEqual(0, host.BaseAddress.Port);
    }

    private static Task<LoopbackMcpHost> Start(string? publicBaseUrl, Action<ApiLiteOptions> configure) =>
        LoopbackMcpHost.StartAsync(
            services => services.AddApiLite(o =>
            {
                o.PublicBaseUrl = publicBaseUrl;
                configure(o);
            }),
            MapWithOneMcpHost);

    private static void MapWithOneMcpHost(WebApplication app)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var registry = typeof(ApiLiteRegistry);
        var gate = (System.Threading.Lock)registry.GetField("Gate", flags)!.GetValue(null)!;
        var modules = (List<ApiLiteModule>)registry.GetField("modules", flags)!.GetValue(null)!;
        var hosts = (List<ApiLiteMcpHostRegistration>)registry.GetField("mcpHosts", flags)!.GetValue(null)!;
        lock (gate)
        {
            var savedModules = modules.ToArray();
            var savedHosts = hosts.ToArray();
            modules.Clear();
            hosts.Clear();
            hosts.Add(new ApiLiteMcpHostRegistration("apil158", nameof(EmptyHost), _ => new EmptyHost()));
            try { app.MapApiLite(); }
            finally
            {
                modules.Clear();
                modules.AddRange(savedModules);
                hosts.Clear();
                hosts.AddRange(savedHosts);
            }
        }
    }

    private static DescribedProvider Provider(string kind) => new(kind switch
    {
        "oauth2" => new AuthSchemeDescriptor("only", OpenApiSecuritySchemeObject.OAuth2([new OAuthFlow(
            OAuthFlowKind.ClientCredentials, null, "https://as.example/token", new Dictionary<string, string>())])),
        "openIdConnect" => new AuthSchemeDescriptor(
            "only", OpenApiSecuritySchemeObject.OpenIdConnect("https://as.example/openid")),
        "bearer+metadata" => new AuthSchemeDescriptor("only", OpenApiSecuritySchemeObject.Http("bearer"))
        {
            ResourceMetadata = new ResourceMetadata(),
        },
        _ => new AuthSchemeDescriptor("only", OpenApiSecuritySchemeObject.Http("bearer")),
    });

    private sealed class EmptyHost : McpHost;

    private sealed class DescribedProvider(AuthSchemeDescriptor descriptor) : IAuthenticationProvider
    {
        public string Name => "only";

        public AuthSchemeDescriptor Descriptor => descriptor;

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken) =>
            Task.FromResult(AuthResult.Anonymous());
    }
}
