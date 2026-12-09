using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class AuthDescriptorIntegrationTests
{
    private static readonly Dictionary<string, string> Scopes = new() { ["read"] = "Read", ["write"] = "Write" };

    [Fact(DisplayName = "[UC-030] a descriptor of each kind is built directly and carries its fields")]
    public void A_descriptor_of_each_kind_is_built_directly()
    {
        OAuthFlow[] flows =
        [
            new(OAuthFlowKind.AuthorizationCode, "https://as.example/a", "https://as.example/t", Scopes)
            {
                RefreshUrl = "https://as.example/r",
            },
            new(OAuthFlowKind.ClientCredentials, null, "https://as.example/t", Scopes),
            new(OAuthFlowKind.Implicit, "https://as.example/a", null, Scopes),
        ];
        var metadata = new ResourceMetadata
        {
            AuthorizationServers = ["https://as.example"],
            ScopesSupported = ["read", "write", "admin"],
        };
        AuthSchemeDescriptor[] descriptors =
        [
            new("bearer", OpenApiSecuritySchemeObject.Http("bearer", "JWT")) { ResourceMetadata = metadata },
            new("api.key", OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Header, "X-Api")),
            new("oauth_2", OpenApiSecuritySchemeObject.OAuth2(flows)),
            new("open-id", OpenApiSecuritySchemeObject.OpenIdConnect("https://id.example/openid")),
        ];

        Assert.Equal(
            [AuthSchemeKind.Http, AuthSchemeKind.ApiKey, AuthSchemeKind.OAuth2, AuthSchemeKind.OpenIdConnect],
            descriptors.Select(d => d.Kind));
        Assert.Equal(["read", "write", "admin"], descriptors[0].ResourceMetadata!.ScopesSupported);
        Assert.Equal("X-Api", descriptors[1].SecurityScheme.ParameterName);
        Assert.Equal("https://as.example/r", descriptors[2].SecurityScheme.Flows[0].RefreshUrl);
        Assert.Equal("Write", descriptors[2].SecurityScheme.Flows[1].Scopes["write"]);
        Assert.Equal("https://id.example/openid", descriptors[3].SecurityScheme.OpenIdConnectUrl);
    }

    [Fact(DisplayName = "[UC-030] a malformed descriptor part is refused in the integration stage too")]
    public void A_malformed_part_is_refused()
    {
        var bearer = OpenApiSecuritySchemeObject.Http("bearer");
        var location = AuthParameterLocation.Query;

        Assert.Throws<ArgumentException>(() => new AuthSchemeDescriptor("a b", bearer));
        Assert.Throws<ArgumentException>(() => OpenApiSecuritySchemeObject.Http("bearer", " "));
        Assert.Equal("q", OpenApiSecuritySchemeObject.ApiKey(location, "q").ParameterName);
        Assert.Throws<ArgumentException>(() => OpenApiSecuritySchemeObject.OAuth2([]));
        Assert.Throws<ArgumentException>(
            () => new OAuthFlow(OAuthFlowKind.Password, "https://as.example/a", "https://as.example/t", Scopes));
        Assert.Throws<ArgumentException>(() => OpenApiSecuritySchemeObject.OpenIdConnect("/openid"));
        Assert.Throws<ArgumentException>(() => new ResourceMetadata { ScopesSupported = ["a b"] });
    }
}
