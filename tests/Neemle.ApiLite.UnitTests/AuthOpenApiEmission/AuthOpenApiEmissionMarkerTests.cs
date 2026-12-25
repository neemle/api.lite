using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class AuthOpenApiEmissionMarkerTests
{
    [Fact(DisplayName = "[UC-030] [APIL-133 AC4] the generator's sentinel is the runtime's")]
    public void The_two_sentinels_are_one() =>
        Assert.Equal(SecurityMarker.Sentinel, Generator.SecurityMarker.Sentinel);

    [Fact(DisplayName = "[SEC][UC-030] [APIL-133 AC6] through MapApiLite with an apiKey provider every generated "
                        + "protected operation names it, never bearer, in a valid document")]
    public void An_api_key_host_names_its_scheme()
    {
        var document = Serve(AuthOpenApiEmissionSource.Module, Using(Key("key")));

        (string Verb, string Path)[] secured =
            [("get", "/method"), ("post", "/permission"), ("delete", "/current"), ("put", "/class")];
        ValidAndEveryOperationNames(document, secured, "key");
        Assert.Empty(OpenApiValidator.Validate(document).SecurityOf("get", "/open/{id}"));
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-133 AC5] a hand-written bearer requirement is served as written when "
                        + "bearer is declared")]
    public void A_declared_bearer_is_not_rewritten()
    {
        var served = Serve(
            Paths(Operation("/a", Alias) + "," + Operation("/b", Marker)), Using(Bearer("p"), Bearer("bearer")));

        Assert.Contains(
            "\"paths\":{" + Operation("/a", Alias) + "," + Operation("/b", """[{"p":[]},{"bearer":[]}]""") + "},",
            served, StringComparison.Ordinal);
    }
}
