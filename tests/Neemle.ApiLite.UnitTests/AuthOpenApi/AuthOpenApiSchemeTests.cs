using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiSchemeTests
{
    private static void Declares(OpenApiSecuritySchemeObject scheme, string expected)
    {
        var document = Document(Rest(new AuthOpenApiProvider("s", scheme)), Operation("/a", Marker));

        Assert.Equal("{\"s\":" + expected + "}", Schemes(document));
        Assert.Empty(OpenApiValidator.Validate(document).Errors);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC3] an http scheme states type, scheme and a bearerFormat only if given")]
    public void Http_schemes()
    {
        Declares(OpenApiSecuritySchemeObject.Http("bearer"), """{"type":"http","scheme":"bearer"}""");
        Declares(OpenApiSecuritySchemeObject.Http("basic"), """{"type":"http","scheme":"basic"}""");
        Declares(
            OpenApiSecuritySchemeObject.Http("bearer", "JWT"),
            """{"type":"http","scheme":"bearer","bearerFormat":"JWT"}""");
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC3] an apiKey scheme states type, name and in")]
    [InlineData(AuthParameterLocation.Header, "header")]
    [InlineData(AuthParameterLocation.Query, "query")]
    [InlineData(AuthParameterLocation.Cookie, "cookie")]
    public void ApiKey_schemes(AuthParameterLocation location, string stated) =>
        Declares(
            OpenApiSecuritySchemeObject.ApiKey(location, "access_key"),
            "{\"type\":\"apiKey\",\"name\":\"access_key\",\"in\":\"" + stated + "\"}");

    [Fact(DisplayName = "[UC-030] [APIL-131 AC3] an oauth2 scheme states each flow with its URLs and its scopes map, "
                        + "http URLs on a non-loopback host included")]
    public void OAuth2_schemes()
    {
        var scopes = new Dictionary<string, string>
        {
            ["a:read"] = "Read \"a\"", ["a:write"] = "Write a", ["a:admin"] = "Administer a",
        };
        const string listed = """{"a:read":"Read \"a\"","a:write":"Write a","a:admin":"Administer a"}""";
        const string auth = "http://keycloak:8080/auth";
        const string token = "http://keycloak:8080/token";

        Declares(
            OpenApiSecuritySchemeObject.OAuth2(
            [
                new OAuthFlow(OAuthFlowKind.AuthorizationCode, auth, token, scopes) { RefreshUrl = token + "/refresh" },
                new OAuthFlow(OAuthFlowKind.ClientCredentials, null, token, scopes),
                new OAuthFlow(OAuthFlowKind.Implicit, auth, null, new Dictionary<string, string>()),
                new OAuthFlow(OAuthFlowKind.Password, null, token, scopes),
            ]),
            "{\"type\":\"oauth2\",\"flows\":{"
            + "\"authorizationCode\":{\"authorizationUrl\":\"" + auth + "\",\"tokenUrl\":\"" + token
            + "\",\"refreshUrl\":\"" + token + "/refresh\",\"scopes\":" + listed + "},"
            + "\"clientCredentials\":{\"tokenUrl\":\"" + token + "\",\"scopes\":" + listed + "},"
            + "\"implicit\":{\"authorizationUrl\":\"" + auth + "\",\"scopes\":{}},"
            + "\"password\":{\"tokenUrl\":\"" + token + "\",\"scopes\":" + listed + "}}}");
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC3] an openIdConnect scheme states openIdConnectUrl, an http URL on a "
                        + "non-loopback host included")]
    public void OpenIdConnect_scheme()
    {
        const string url = "http://keycloak:8080/.well-known/openid-configuration";

        Declares(
            OpenApiSecuritySchemeObject.OpenIdConnect(url),
            "{\"type\":\"openIdConnect\",\"openIdConnectUrl\":\"" + url + "\"}");
    }
}
