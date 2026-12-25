using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class AuthOpenApiStartupTests
{
    private const string Head =
        "Neemle.ApiLite: the OpenAPI document names security schemes that no REST provider declares:\n";

    private static void Refused(string paths, Action<ApiLiteOptions> configure, string lines)
    {
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Paths(paths));
            var routes = Build(configure);

            var thrown = Assert.Throws<InvalidOperationException>(() => routes.MapApiLite());

            Assert.Equal(Head + lines, thrown.Message);
            Assert.Empty(routes.DataSources);
        });
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-131 AC4] every operation naming a scheme no provider declares is refused "
                        + "by operation and path, and no route is mapped")]
    public void Undeclared_names_are_refused()
    {
        var paths = string.Join(
            ",",
            Operation("/a", """[{"ghost":[]}]"""),
            Operation("/b", """[{"p":[]},{"ghost":[]}]""", "post"),
            Operation("/c", """[{"P":[],"other":[]}]""", "delete"),
            Operation("/d", """[{"p":[]}]"""));

        Refused(
            paths,
            o => o.Auth.Rest.Use(Bearer("p")),
            "- get /a names the security scheme 'ghost'\n- post /b names the security scheme 'ghost'\n"
            + "- delete /c names the security scheme 'P'\n- delete /c names the security scheme 'other'");
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-133 AC5] a hand-written bearer requirement is refused at start-up when "
                        + "a provider is configured and bearer is not declared")]
    public void An_undeclared_bearer_is_refused() =>
        Refused(
            Operation("/a", Alias), o => o.Auth.Rest.Use(Bearer("p")), "- get /a names the security scheme 'bearer'");

    [Theory(DisplayName = "[SEC][UC-030] [APIL-131 AC4] with no REST provider a marker is not rewritten away: its "
                          + "name is refused as undeclared")]
    [InlineData(Alias, "bearer")]
    [InlineData(Marker, "@apilite.rest")]
    public void Without_a_provider_nothing_is_dropped(string marker, string name) =>
        Refused(Operation("/a", marker), _ => { }, "- get /a names the security scheme '" + name + "'");

    [Fact(DisplayName = "[SEC][UC-030] [APIL-131 AC4] a provider configured on the MCP surface declares nothing for "
                        + "a REST operation")]
    public void An_mcp_provider_declares_nothing_for_rest() =>
        Refused(
            Operation("/a", Alias),
            o => o.Auth.Mcp.Use(Bearer("bearer")),
            "- get /a names the security scheme 'bearer'");

    [Theory(DisplayName = "[SEC][UC-030] [APIL-131 AC4] an undeclared name in a later module only is refused")]
    [InlineData("p", "ghost")]
    [InlineData("p", "ghost", "p")]
    [InlineData("p", "p", "ghost")]
    public void Every_module_is_checked(params string[] schemes)
    {
        Isolated(() =>
        {
            for (var i = 0; i < schemes.Length; i++)
            {
                var paths = Operation("/" + i, "[{\"" + schemes[i] + "\":[]}]");
                ApiLiteRegistry.Register(new ApiLiteModule("AuthOpenApi" + i, _ => { }, paths, "", []));
            }

            var routes = Build(o => o.Auth.Rest.Use(Bearer("p")));

            var thrown = Assert.Throws<InvalidOperationException>(() => routes.MapApiLite());

            var offender = Array.IndexOf(schemes, "ghost");
            Assert.Equal(Head + "- get /" + offender + " names the security scheme 'ghost'", thrown.Message);
            Assert.Empty(routes.DataSources);
        });
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC4] operations naming declared schemes, or none, start")]
    public void Declared_names_start()
    {
        var paths = string.Join(
            ",", Operation("/a", """[{"p":[]}]"""), Operation("/b", "[]"), Operation("/c", null));

        Isolated(() =>
        {
            ApiLiteRegistry.Register(Paths(paths));
            var routes = Build(o => o.Auth.Rest.Use(Bearer("p")));

            routes.MapApiLite();

            Assert.NotEmpty(routes.DataSources);
        });
    }
}
