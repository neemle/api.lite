using System.Text.Json;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiEmissionComposeTests
{
    private static string Compose(string paths, params OpenApiSecurityScheme[] schemes) =>
        OpenApiDocument.Compose(
            new OpenApiInfo("t", "1"), paths, AuthOpenApiEmissionSource.Module.OpenApiSchemas, schemes);

    private static OpenApiSecurityScheme Http(string name) => new(name, "http", "bearer");

    [Fact(DisplayName = "[UC-030] [APIL-133 AC7] a composed document states one requirement per passed scheme, in "
                        + "that order, where the generator wrote the sentinel")]
    public void The_sentinel_becomes_the_passed_schemes()
    {
        var validation = OpenApiValidator.Validate(
            Compose(AuthOpenApiEmissionSource.Paths, Http("second"), Http("first")));

        Assert.Empty(validation.Findings);
        Assert.Equal(
            ["second", "first"], validation.SecurityOf("get", "/method").SelectMany(r => r.Schemes.Keys));
        Assert.Empty(validation.SecurityOf("get", "/open/{id}"));
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-133 AC7] with no passed scheme the requirement list of a generated "
                        + "operation is empty and its 401 response stays")]
    public void No_scheme_is_an_empty_list()
    {
        using var document = JsonDocument.Parse(Compose(AuthOpenApiEmissionSource.Paths));
        var operation = document.RootElement.GetProperty("paths").GetProperty("/method").GetProperty("get");

        Assert.Equal("[]", operation.GetProperty("security").GetRawText());
        Assert.Equal(
            ApiHelpers.UnauthorizedText,
            operation.GetProperty("responses").GetProperty("401").GetProperty("description").GetString());
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-133 AC7] a scheme name is escaped where it is written")]
    public void A_scheme_name_is_escaped() =>
        Assert.Contains(
            "\"paths\":{" + Operation("/a", """[{"a\"b":[]}]""") + "},",
            Compose(Operation("/a", Marker), Http("a\"b")), StringComparison.Ordinal);

    [Theory(DisplayName = "[UC-030] [APIL-133 AC7] paths that hold no sentinel security value are written byte for "
                          + "byte")]
    [InlineData("P")]
    [InlineData("""
                "/a" : {"get" : {"security" : [{"own":[]}] }}
                """)]
    [InlineData("\"/a\":{\"get\":{\"description\":\"" + SecurityMarker.SchemeName + "\",\"x-marker\":" + Marker + "}}")]
    public void Other_paths_are_kept(string paths) =>
        Assert.Contains("\"paths\":{" + paths + "},", Compose(paths, Http("own")), StringComparison.Ordinal);

    [Theory(DisplayName = "[SEC][UC-030] [APIL-133 AC7] a scheme whose type needs more than a scheme name is refused "
                          + "without its definition, never written as an invalid component")]
    [InlineData("apiKey")]
    [InlineData("oauth2")]
    [InlineData("openIdConnect")]
    public void An_incomplete_component_is_refused(string type) =>
        Assert.Throws<ArgumentException>(() => Compose("", new OpenApiSecurityScheme("k", type, "q")));

    [Fact(DisplayName = "[SEC][UC-030] [APIL-133 AC7] a scheme given by its definition is written as a valid "
                        + "component that the protected operations name")]
    public void A_defined_scheme_is_a_valid_component()
    {
        var key = new OpenApiSecurityScheme(
            "key", OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Header, "X-Key"));
        var oidc = new OpenApiSecurityScheme(
            "oidc", OpenApiSecuritySchemeObject.OpenIdConnect("https://as.example/openid"));

        var document = Compose(AuthOpenApiEmissionSource.Paths, key, oidc);

        Assert.Empty(OpenApiValidator.Validate(document).Findings);
        Assert.Equal(
            """{"key":{"type":"apiKey","name":"X-Key","in":"header"},"oidc":"""
            + """{"type":"openIdConnect","openIdConnectUrl":"https://as.example/openid"}}""",
            Schemes(document));
        ValidAndEveryOperationNames(document, [("get", "/method")], "key", "oidc");
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-133 AC7] a scheme built from a definition object is refused without "
                        + "the object")]
    public void A_missing_definition_is_refused() =>
        Assert.Throws<ArgumentNullException>(() => new OpenApiSecurityScheme("k", null!));
}
