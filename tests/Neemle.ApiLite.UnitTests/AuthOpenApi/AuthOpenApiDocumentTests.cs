using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class AuthOpenApiDocumentTests
{
    private const string BearerScheme = """{"type":"http","scheme":"bearer"}""";

    private static readonly string Protected = string.Join(
        ",", Operation("/a", Marker), Operation("/b", Marker, "post"), Operation("/c", Marker, "delete"));

    private static string Serve(Action<ApiLiteOptions> configure, params Type[] registered)
    {
        var document = "";
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Paths(Protected, new ApiLiteRequirement(typeof(IAuthenticator), "Things.All")));
            var routes = Build(configure, registered);
            routes.MapApiLite();
            document = Served(routes).GetAwaiter().GetResult();
        });
        return document;
    }

    private static void ValidAndEveryOperationNames(string document, params string[] names)
    {
        var validation = OpenApiValidator.Validate(document);
        Assert.Empty(validation.Errors);
        foreach (var (verb, path) in new[] { ("get", "/a"), ("post", "/b"), ("delete", "/c") })
            Assert.Equal(names, validation.SecurityOf(verb, path).Select(r => Assert.Single(r.Schemes).Key));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a host with only an IAuthenticator serves a valid document that "
                        + "declares bearer as an http bearer scheme")]
    public void The_legacy_host_declares_bearer()
    {
        var document = Serve(_ => { }, typeof(IAuthenticator));

        Assert.Equal("{\"bearer\":" + BearerScheme + "}", Schemes(document));
        ValidAndEveryOperationNames(document, "bearer");
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC2] a host with a PAT provider only declares pat and no bearer, and "
                        + "every operation names pat")]
    public void A_pat_host_declares_pat_only()
    {
        var document = Serve(o => o.Auth.Rest.Use(Bearer("pat")), typeof(IAuthenticator));

        Assert.Equal("{\"pat\":" + BearerScheme + "}", Schemes(document));
        ValidAndEveryOperationNames(document, "pat");
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC2] a host with an apiKey provider and an oauth2 provider declares "
                        + "exactly those two")]
    public void A_key_and_oauth_host_declares_those()
    {
        var document = Serve(o => o.Auth.Rest.Use(Key("key")).Use(Code("oauth")));

        const string key = """{"type":"apiKey","name":"X-Key","in":"header"}""";
        const string flow = """{"tokenUrl":"http://keycloak:8080/token","scopes":{"things:read":"Read things"}}""";
        Assert.Equal(
            "{\"key\":" + key + ",\"oauth\":{\"type\":\"oauth2\",\"flows\":{\"clientCredentials\":" + flow + "}}}",
            Schemes(document));
        ValidAndEveryOperationNames(document, "key", "oauth");
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC7] a provider of the MCP surface alone is not in the REST document, a "
                        + "provider of the REST surface alone is")]
    public void Only_rest_providers_are_declared()
    {
        var document = Serve(o =>
        {
            o.Auth.Mcp.Use(Bearer("mcp-only"));
            o.Auth.Rest.Use(Bearer("rest-only"));
        });

        Assert.Equal("{\"rest-only\":" + BearerScheme + "}", Schemes(document));
        Assert.DoesNotContain("mcp-only", document, StringComparison.Ordinal);
        ValidAndEveryOperationNames(document, "rest-only");
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a host with providers and no protected operation still declares them")]
    public void Providers_are_declared_without_a_protected_operation()
    {
        var document = Document(Rest(Bearer("a"), Bearer("b"), Bearer("c")), Operation("/open", null));

        Assert.Equal(
            "{\"a\":" + BearerScheme + ",\"b\":" + BearerScheme + ",\"c\":" + BearerScheme + "}", Schemes(document));
        Assert.Empty(OpenApiValidator.Validate(document).Errors);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC8] with no REST provider the document has no securitySchemes member "
                        + "and keeps the fragment's bytes")]
    public void No_provider_adds_nothing()
    {
        var options = new ApiLiteOptions();
        options.Auth.Mcp.Use(Bearer("mcp-only"));

        var document = Document(options, Operation("/open", null));

        Assert.Equal(
            "{\"openapi\":\"3.0.3\",\"info\":{\"title\":\"API\",\"version\":\"1.0.0\"},\"paths\":{"
            + Operation("/open", null) + "},\"components\":{\"schemas\":{}}}",
            document);
    }
}
