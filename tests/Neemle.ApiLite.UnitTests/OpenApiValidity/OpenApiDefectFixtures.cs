using Xunit;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiDefectFixtures
{
    private const string Op = "$.paths['/things'].get";

    private const string Schemes = "$.components.securitySchemes";

    private const string OAuthPath = Schemes + ".oauth";

    public static TheoryData<string, string, string, string> Rows => new()
    {
        { "invalid JSON", "{\"openapi\":", OpenApiRules.Syntax, "$" },
        { "openapi missing", OpenApiDocs.Doc("{}").Replace("\"openapi\":\"3.0.3\",", ""), OpenApiRules.RootField,
            "$.openapi" },
        { "openapi names version 2.0", OpenApiDocs.Doc("{}").Replace("3.0.3", "2.0"), OpenApiRules.RootField,
            "$.openapi" },
        { "info.version missing", OpenApiDocs.Doc("{}").Replace(",\"version\":\"1\"", ""), OpenApiRules.InfoField,
            "$.info.version" },
        { "paths missing", "{\"openapi\":\"3.0.3\",\"info\":{\"title\":\"T\",\"version\":\"1\"}}",
            OpenApiRules.PathsObject, "$" },
        { "undeclared scheme in an operation",
            OpenApiDocs.Doc(OpenApiDocs.Schemes("{}"), "[{\"bearer\":[]}]"),
            OpenApiRules.UndeclaredScheme, Op + ".security[0].bearer" },
        { "today's AddApiLite document: the operation names bearer, components declare no securitySchemes",
            "{\"openapi\":\"3.0.3\",\"info\":{\"title\":\"api\",\"version\":\"1\"},\"paths\":{\"/api/v1/things\":"
            + "{\"get\":{\"security\":[{\"bearer\":[]}],\"responses\":{\"200\":{\"description\":\"OK\"}}}}},"
            + "\"components\":{\"schemas\":{}}}",
            OpenApiRules.UndeclaredScheme, "$.paths['/api/v1/things'].get.security[0].bearer" },
        { "undeclared scheme in the root security",
            OpenApiDocs.Doc("{}").Replace("\"paths\"", "\"security\":[{\"bearer\":[]}],\"paths\""),
            OpenApiRules.UndeclaredScheme, "$.security[0].bearer" },
        { "apiKey without name",
            OpenApiDocs.Doc(OpenApiDocs.Schemes("{\"pat\":{\"type\":\"apiKey\",\"in\":\"header\"}}")),
            OpenApiRules.SchemeField, Schemes + ".pat" },
        { "apiKey in a place the specification does not list",
            OpenApiDocs.Doc(OpenApiDocs.Schemes("{\"pat\":{\"type\":\"apiKey\",\"in\":\"body\",\"name\":\"k\"}}")),
            OpenApiRules.SchemeField, Schemes + ".pat" },
        { "http without scheme",
            OpenApiDocs.Doc(OpenApiDocs.Schemes("{\"bearer\":{\"type\":\"http\"}}")),
            OpenApiRules.SchemeField, Schemes + ".bearer" },
        { "oauth2 without flows",
            OpenApiDocs.Doc(OpenApiDocs.Schemes("{\"oauth\":{\"type\":\"oauth2\"}}")),
            OpenApiRules.SchemeField, OAuthPath },
        { "oauth2 authorizationCode without tokenUrl",
            OpenApiDocs.Doc(OpenApiDocs.OAuth(
                "{\"authorizationCode\":{\"authorizationUrl\":\"https://id.example/a\",\"scopes\":{}}}")),
            OpenApiRules.FlowField, OAuthPath + ".flows.authorizationCode" },
        { "openIdConnect without URL",
            OpenApiDocs.Doc(OpenApiDocs.Schemes("{\"oidc\":{\"type\":\"openIdConnect\"}}")),
            OpenApiRules.SchemeField, Schemes + ".oidc" },
        { "scheme of an unknown type",
            OpenApiDocs.Doc(OpenApiDocs.Schemes("{\"saml\":{\"type\":\"saml\"}}")),
            OpenApiRules.SchemeField, Schemes + ".saml" },
        { "an internal $ref to a pointer the document does not hold",
            OpenApiDocs.Doc("{}", "[]", "{\"200\":{\"$ref\":\"#/components/responses/Missing\"}}"),
            OpenApiRules.UnresolvedRef, Op + ".responses.200['$ref']" },
        { "an internal $ref to an array index past the end",
            OpenApiDocs.Doc("{\"schemas\":{\"Pair\":{\"allOf\":[{\"type\":\"string\"}]},"
                + "\"First\":{\"$ref\":\"#/components/schemas/Pair/allOf/1\"}}}"),
            OpenApiRules.UnresolvedRef, "$.components.schemas.First['$ref']" },
        { "an external $ref (it does not start with '#')",
            OpenApiDocs.Doc("{}", "[]", "{\"200\":{\"$ref\":\"https://example.com/r.json#/Ok\"}}"),
            OpenApiRules.UnresolvedRef, Op + ".responses.200['$ref']" },
        { "missing responses",
            OpenApiDocs.Doc("{}").Replace(",\"responses\":" + OpenApiDocs.Ok, ""),
            OpenApiRules.ResponsesMissing, Op },
        { "empty responses", OpenApiDocs.Doc("{}", "[]", "{}"), OpenApiRules.ResponsesEmpty, Op + ".responses" },
        { "a response without description", OpenApiDocs.Doc("{}", "[]", "{\"200\":{}}"),
            OpenApiRules.ResponseDescription, Op + ".responses.200" },
        { "a component response without description",
            OpenApiDocs.Doc("{\"responses\":{\"Gone\":{\"content\":{}}}}"),
            OpenApiRules.ResponseDescription, "$.components.responses.Gone" },
        { "a scope in an http requirement",
            OpenApiDocs.Doc(OpenApiDocs.Schemes(OpenApiDocs.Bearer), "[{\"bearer\":[\"read\"]}]"),
            OpenApiRules.ScopeNotEmpty, Op + ".security[0].bearer" },
        { "a scope list that is not an array of strings",
            OpenApiDocs.Doc(OpenApiDocs.Schemes(OpenApiDocs.Bearer), "[{\"bearer\":\"read\"}]"),
            OpenApiRules.RequirementShape, Op + ".security[0].bearer" },
        { "a component key with a space", OpenApiDocs.SchemaKey("a b"), OpenApiRules.ComponentKey,
            "$.components.schemas['a b']" },
        { "a scope in an apiKey requirement",
            OpenApiDocs.Doc(OpenApiDocs.Schemes(OpenApiDocs.ApiKey), "[{\"pat\":[\"read\"]}]"),
            OpenApiRules.ScopeNotEmpty, Op + ".security[0].pat" },
    };
}
