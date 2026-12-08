using Xunit;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiValidFixtures
{
    private const string Scheme = "OpenAPI 3.0.3 4.7.27 Security Scheme Object";

    private const string Requirement = "OpenAPI 3.0.3 4.7.30 Security Requirement Object";

    public static TheoryData<string, string, string> Rows => new()
    {
        {
            "http bearer", Scheme,
            OpenApiDocs.Doc(OpenApiDocs.Schemes(OpenApiDocs.Bearer), "[{\"bearer\":[]}]")
        },
        {
            "apiKey in a header", Scheme,
            OpenApiDocs.Doc(OpenApiDocs.Schemes(OpenApiDocs.ApiKey), "[{\"pat\":[]}]")
        },
        {
            "oauth2 authorizationCode, an oauth2 requirement lists scopes", Requirement,
            OpenApiDocs.Doc(OpenApiDocs.OAuth(
                "{\"authorizationCode\":{\"authorizationUrl\":\"https://id.example/authorize\","
                + "\"tokenUrl\":\"https://id.example/token\",\"scopes\":{\"things.read\":\"read things\"}}}"),
                "[{\"oauth\":[\"things.read\"]}]")
        },
        {
            "oauth2 clientCredentials with an empty scope map", Scheme,
            OpenApiDocs.Doc(OpenApiDocs.OAuth(
                "{\"clientCredentials\":{\"tokenUrl\":\"https://id.example/token\",\"scopes\":{}}}"),
                "[{\"oauth\":[]}]")
        },
        {
            "openIdConnect, its requirement lists scopes", Requirement,
            OpenApiDocs.Doc(OpenApiDocs.Schemes(
                "{\"oidc\":{\"type\":\"openIdConnect\","
                + "\"openIdConnectUrl\":\"https://id.example/.well-known/openid-configuration\"}}"),
                "[{\"oidc\":[\"openid\"]}]")
        },
    };
}
