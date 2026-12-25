using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class AuthOpenApiEmissionMarkerTests
{
    private static string Served(string paths, params IAuthenticationProvider[] providers) =>
        Served(Paths(paths), providers);

    private static string Served(ApiLiteModule module, params IAuthenticationProvider[] providers)
    {
        var document = "";
        Isolated(() =>
        {
            ApiLiteRegistry.Register(module);
            var routes = Build(o =>
            {
                foreach (var provider in providers) o.Auth.Rest.Use(provider);
            });

            routes.MapApiLite();

            document = AuthOpenApiFixtures.Served(routes).GetAwaiter().GetResult();
        });
        return document;
    }

    [Fact(DisplayName = "[UC-030] [APIL-133 AC4] the generator's sentinel is the runtime's")]
    public void The_two_sentinels_are_one() =>
        Assert.Equal(SecurityMarker.Sentinel, OpenApiGenerator.SecuritySentinel);

    [Fact(DisplayName = "[SEC][UC-030] [APIL-133 AC6] through MapApiLite with an apiKey provider every generated "
                        + "protected operation names it, never bearer, in a valid document")]
    public void An_api_key_host_names_its_scheme()
    {
        var validation = OpenApiValidator.Validate(Served(AuthOpenApiEmissionSource.Module, Key("key")));

        Assert.Empty(validation.Findings);
        (string Verb, string Path)[] secured =
            [("get", "/method"), ("post", "/permission"), ("delete", "/current"), ("put", "/class")];
        foreach (var (verb, path) in secured)
            Assert.Equal(["key"], validation.SecurityOf(verb, path).SelectMany(r => r.Schemes.Keys));
        Assert.Empty(validation.SecurityOf("get", "/open/{id}"));
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-133 AC5] a hand-written bearer requirement is served as written when "
                        + "bearer is declared")]
    public void A_declared_bearer_is_not_rewritten()
    {
        var served = Served(
            Operation("/a", Alias) + "," + Operation("/b", Marker), Bearer("p"), Bearer("bearer"));

        Assert.Contains(
            "\"paths\":{" + Operation("/a", Alias) + "," + Operation("/b", """[{"p":[]},{"bearer":[]}]""") + "},",
            served, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-133 AC5] a hand-written bearer requirement is refused at start-up when "
                        + "bearer is not declared")]
    public void An_undeclared_bearer_is_refused()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => Served(Operation("/a", Alias), Bearer("p")));

        Assert.Equal(
            "Neemle.ApiLite: the OpenAPI document names security schemes that no REST provider declares:\n"
            + "- get /a names the security scheme 'bearer'",
            thrown.Message);
    }
}
