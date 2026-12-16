using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiAlternativeTests
{
    [Fact(DisplayName = "[UC-030] [APIL-131 AC6] three REST providers give three alternative requirement objects in "
                        + "provider order, never one object with three keys")]
    public void Providers_are_alternatives()
    {
        var options = Rest(Key("zeta"), Bearer("alpha"), Code("mid"));

        var validation = OpenApiValidator.Validate(Document(options, Operation("/a", Marker)));

        Assert.Empty(validation.Errors);
        Assert.Equal(
            ["zeta", "alpha", "mid"],
            validation.SecurityOf("get", "/a").Select(r => Assert.Single(r.Schemes).Key));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC6] an operation without protection keeps no security member")]
    public void An_open_operation_stays_open()
    {
        var paths = string.Join(",", Operation("/a", Marker), Operation("/b", null), Operation("/c", Marker));

        var validation = OpenApiValidator.Validate(Document(Rest(Key("k"), Bearer("b"), Code("c")), paths));

        Assert.Empty(validation.Errors);
        Assert.Equal(3, validation.SecurityOf("get", "/a").Count);
        Assert.Empty(validation.SecurityOf("get", "/b"));
        Assert.Equal(3, validation.SecurityOf("get", "/c").Count);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC6] a scope list is carried by an oauth2 and an openIdConnect "
                        + "requirement and is empty for http and apiKey")]
    public void Scopes_follow_the_scheme_type()
    {
        var oidc = new AuthOpenApiProvider(
            "oidc", OpenApiSecuritySchemeObject.OpenIdConnect("http://keycloak:8080/openid-configuration"));

        var alternatives = RestSecurityJson.Alternatives(
            [Code("oauth"), oidc, Bearer("jwt"), Key("key")], ["a:read", "a:write", "a:admin"]);

        Assert.Equal(
            """[{"oauth":["a:read","a:write","a:admin"]},{"oidc":["a:read","a:write","a:admin"]},"""
            + """{"jwt":[]},{"key":[]}]""",
            alternatives);
    }
}
