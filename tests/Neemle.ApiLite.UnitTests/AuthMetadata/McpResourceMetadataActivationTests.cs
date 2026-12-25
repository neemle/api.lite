using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Xunit;
using static Neemle.ApiLite.Tests.MetadataProviders;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class McpResourceMetadataActivationTests
{
    private const string Path = "/.well-known/oauth-protected-resource/mcp";

    [Theory(DisplayName = "[UC-032] [APIL-139 AC6] oauth2, openIdConnect and any kind with ResourceMetadata serve "
        + "the document")]
    [InlineData("oauth2")]
    [InlineData("openIdConnect")]
    [InlineData("bearer+metadata")]
    [InlineData("apiKey+metadata")]
    public async Task A_qualifying_provider_serves(string kind)
    {
        var host = Start(o => o.Auth.Mcp.Use(Provider(Of(kind))));

        var reply = await host.Send(Path);

        Assert.Equal(200, reply.Status);
        Assert.Equal("https://api.example/mcp", Root(reply).GetProperty("resource").GetString());
    }

    [Theory(DisplayName = "[UC-032] [APIL-139 AC2 AC6] apiKey and plain bearer without ResourceMetadata serve no "
        + "document, marked as a resource server or not")]
    [InlineData("apiKey", false)]
    [InlineData("bearer", false)]
    [InlineData("bearer", true)]
    [InlineData("apiKey", true)]
    public void A_plain_provider_maps_nothing(string kind, bool resourceServer)
    {
        var host = Start(o => o.Auth.Mcp.Use(Provider(Of(kind)), p => { if (resourceServer) p.AsResourceServer(); }));

        Assert.Empty(WellKnown(host));
    }

    [Fact(DisplayName = "[UC-032] [APIL-139 AC2] a host with only its own IAuthenticator serves no document")]
    public void A_legacy_host_maps_nothing()
    {
        var host = ChainHost.Start(
            o => o.PublicBaseUrl = "https://api.example", host: new NoOne(), rest: false);

        Assert.Empty(WellKnown(host));
    }

    [Fact(DisplayName = "[UC-032] [APIL-139] with no MCP host there is no resource and no document")]
    public void No_mcp_host_maps_nothing()
    {
        var host = ChainHost.Start(
            o =>
            {
                o.PublicBaseUrl = "https://api.example";
                o.Auth.Use(Provider(OAuth2()));
            },
            mcp: false);

        Assert.Empty(WellKnown(host));
    }

    [Fact(DisplayName = "[SEC][UC-032] [APIL-139 AC2] a REST oauth2 provider writes none of its servers or scopes")]
    public async Task Rest_values_are_not_published()
    {
        var host = ChainHost.Start(o =>
        {
            o.PublicBaseUrl = "https://api.example";
            o.Auth.Rest.Use(Provider(OAuth2(
                Metadata(["https://rest-as.example"], ["rest.read"]), "rest", Client("rest.flow"))));
            o.Auth.Mcp.Use(Provider(OAuth2(Metadata(["https://as.example"], ["read"]))));
        });

        var reply = await host.Send(Path);

        Assert.Equal(
            """{"resource":"https://api.example/mcp","authorization_servers":["https://as.example"],"""
                + """
                "scopes_supported":["read"],"bearer_methods_supported":["header"]}
                """,
            reply.Body);
    }

    [Fact(DisplayName = "[UC-032] [APIL-139] a plain provider between two qualifying ones leaves their values in "
        + "provider list order")]
    public async Task Qualifying_providers_contribute_in_list_order()
    {
        var host = Start(o => o.Auth.Mcp
            .Use(Provider(ApiKey()))
            .Use(Provider(Bearer(Metadata(["https://b.example"]), "second")))
            .Use(Provider(Bearer(name: "plain")))
            .Use(Provider(OAuth2(Metadata(["https://a.example"]), "third"))));

        var servers = Root(await host.Send(Path)).GetProperty("authorization_servers");

        Assert.Equal(
            ["https://b.example", "https://a.example"], servers.EnumerateArray().Select(s => s.GetString()!));
    }

    [Fact(DisplayName = "[SEC][UC-033] [APIL-139 AC5] no authorization, token, refresh or discovery URL of a "
        + "descriptor is in the body, which holds only the RFC 9728 members")]
    public async Task No_endpoint_url_is_published()
    {
        var code = new OAuthFlow(
            OAuthFlowKind.AuthorizationCode, "https://as.example/sentinel-authorize",
            "https://as.example/sentinel-token", Scopes("read"))
        {
            RefreshUrl = "https://as.example/sentinel-refresh",
        };
        var host = Start(o => o.Auth.Mcp
            .Use(Provider(OAuth2(Metadata(["https://as.example"]), flows: code)))
            .Use(Provider(OpenId("https://as.example/sentinel-discovery"))));

        var reply = await host.Send(Path);

        Assert.DoesNotContain("sentinel", reply.Body, StringComparison.Ordinal);
        Assert.Equal(
            ["resource", "authorization_servers", "scopes_supported", "bearer_methods_supported"],
            Root(reply).EnumerateObject().Select(member => member.Name));
    }

    private static AuthSchemeDescriptor Of(string kind) => kind switch
    {
        "oauth2" => OAuth2(),
        "openIdConnect" => OpenId(),
        "bearer+metadata" => Bearer(Metadata()),
        "apiKey+metadata" => ApiKey(Metadata()),
        "apiKey" => ApiKey(),
        _ => Bearer(),
    };

    private static ChainHost Start(Action<ApiLiteOptions> configure) => ChainHost.Start(
        o =>
        {
            o.PublicBaseUrl = "https://api.example";
            configure(o);
        },
        rest: false);

    private static string[] WellKnown(ChainHost host) =>
        [.. host.Endpoints().Select(e => e.RoutePattern.RawText!).Where(raw => raw.StartsWith("/.well-known"))];

    private static JsonElement Root(ChainReply reply) => JsonDocument.Parse(reply.Body).RootElement;

    private sealed class NoOne : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) => null;
    }
}
