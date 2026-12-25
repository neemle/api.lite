using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiEmissionComposeTests
{
    private static string Compose(string paths, params OpenApiSecurityScheme[] schemes) =>
        OpenApiDocument.Compose(
            new OpenApiInfo("t", "1"), paths, "\"Note\":{\"type\":\"object\"}", schemes);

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

    [Fact(DisplayName = "[SEC][UC-030] [APIL-133 AC7] with no passed scheme the requirement list is empty and the 401 "
                        + "response stays")]
    public void No_scheme_is_an_empty_list() =>
        Assert.Contains(
            "\"paths\":{" + Operation("/a", "[]") + "},", Compose(Operation("/a", Marker)), StringComparison.Ordinal);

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
    [InlineData("""
                "/a":{"get":{"description":"@apilite.rest","x-marker":[{"@apilite.rest":[]}]}}
                """)]
    public void Other_paths_are_kept(string paths) =>
        Assert.Contains("\"paths\":{" + paths + "},", Compose(paths, Http("own")), StringComparison.Ordinal);
}
