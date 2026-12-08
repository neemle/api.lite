using Xunit;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiValidFixtures
{
    private const string Scheme = "OpenAPI 3.0.3 4.7.27 Security Scheme Object";

    private const string Requirement = "OpenAPI 3.0.3 4.7.30 Security Requirement Object";

    private const string Reference = "OpenAPI 3.0.3 4.7.23 Reference Object";

    public static TheoryData<string, string, string> Rows => new()
    {
        {
            "an internal $ref to a component response that holds a description", Reference,
            OpenApiDocs.Doc("{\"responses\":{\"Fine\":{\"description\":\"fine\"}}}", "[]",
                "{\"200\":{\"$ref\":\"#/components/responses/Fine\"}}")
        },
        {
            "an internal $ref whose pointer holds ~1 and ~0 escapes", Reference,
            OpenApiDocs.Head + "\"paths\":{\"/a~b\":{\"get\":{\"responses\":" + OpenApiDocs.Ok + "}},"
            + "\"/things\":{\"get\":{\"responses\":{\"200\":{\"$ref\":\"#/paths/~1a~0b/get/responses/200\"}}}}},"
            + "\"components\":{}}"
        },
        {
            "an internal $ref whose pointer steps into an array by index", Reference,
            OpenApiDocs.Doc("{\"schemas\":{\"Pair\":{\"allOf\":[{\"type\":\"string\"}]},"
                + "\"First\":{\"$ref\":\"#/components/schemas/Pair/allOf/0\"}}}")
        },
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
