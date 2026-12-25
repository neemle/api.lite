using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class AuthOpenApiHandWrittenTests
{
    private const string Shapes =
        "Neemle.ApiLite: the OpenAPI document holds security values that are not arrays of security requirement "
        + "objects:\n";

    private const string Head =
        "Neemle.ApiLite: the OpenAPI document names security schemes that no REST provider declares:\n";

    private static void ServedAs(string paths, string expected) => Isolated(() =>
    {
        ApiLiteRegistry.Register(Paths(paths));
        var routes = Build(o => o.Auth.Rest.Use(Bearer("p")));

        routes.MapApiLite();

        var document = AuthOpenApiFixtures.Served(routes).GetAwaiter().GetResult();
        Assert.Contains("\"paths\":{" + expected + "},\"components\"", document, StringComparison.Ordinal);
    });

    private static void Refused(string paths, string message) => Isolated(() =>
    {
        ApiLiteRegistry.Register(Paths(paths));
        var routes = Build(o => o.Auth.Rest.Use(Bearer("p")));

        var thrown = Assert.Throws<InvalidOperationException>(() => routes.MapApiLite());

        Assert.Equal(message, thrown.Message);
        Assert.Empty(routes.DataSources);
    });

    private static string Nested(int levels, string leaf, string open, string close) =>
        string.Concat(Enumerable.Repeat(open, levels)) + leaf + string.Concat(Enumerable.Repeat(close, levels));

    [Theory(DisplayName = "[UC-030] [APIL-131 AC5] a hand-written fragment with a deeply nested schema is served, "
                          + "its marker rewritten")]
    [InlineData(32)]
    [InlineData(64)]
    [InlineData(500)]
    public void A_deep_schema_is_served(int levels)
    {
        var schema = Nested(levels, "{}", """{"type":"object","properties":{"x":""", "}}");
        var body = "\"requestBody\":{\"content\":{\"application/json\":{\"schema\":" + schema + "}}},";

        ServedAs(Operation("/a", Marker, "post", body), Operation("/a", """[{"p":[]}]""", "post", body));
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-131 AC4] a deeply nested security value is checked like any other")]
    public void A_deep_security_value_is_checked()
    {
        var scopes = Nested(100, "", "[", "]");

        Refused(
            Operation("/a", "[{\"ghost\":" + scopes + "}]"),
            Head + "- get /a names the security scheme 'ghost'");
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC4] a security member outside an operation is neither checked nor "
                          + "rewritten")]
    [InlineData("""
                "/a":{"x-meta":{"security":[{"ghost":[]}]}}
                """)]
    [InlineData("""
                "/a":{"x-a":{"security":{}},"x-b":{"security":null},"x-c":{"security":[{"bearer":[]}]}}
                """)]
    [InlineData("""
                "x-docs":{"security":{},"x-a":{"security":[{"ghost":[]}]},"summary":{"security":[{"bearer":[]}]}}
                """)]
    [InlineData("""
                "/a":{"get":{}},"/b":[{"security":[{"ghost":[]}]}]
                """)]
    public void Only_operations_are_read(string paths) => ServedAs(paths, paths);

    [Fact(DisplayName = "[SEC][UC-030] [APIL-131 AC4] a member directly under paths is read as a path item even "
                        + "when its name starts with x-")]
    public void An_x_member_under_paths_is_a_path_item()
    {
        ServedAs(Operation("x-docs", Marker), Operation("x-docs", """[{"p":[]}]"""));
        Refused(Operation("x-docs", """[{"ghost":[]}]"""), Head + "- get x-docs names the security scheme 'ghost'");
        Refused(Operation("x-docs", "{}"), Shapes + "- get x-docs");
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-131 AC4] the operation of every HTTP method key is checked")]
    public void Every_method_is_checked()
    {
        string[] methods = ["get", "put", "post", "delete", "options", "head", "patch", "trace"];
        var operations = methods.Select(m => "\"" + m + "\":{\"security\":[{\"ghost\":[]}]}");
        var lines = methods.Select(m => "- " + m + " /a names the security scheme 'ghost'");

        Refused("\"/a\":{" + string.Join(",", operations) + "}", Head + string.Join("\n", lines));
    }

    [Theory(DisplayName = "[SEC][UC-030] [APIL-131 AC4] a security value that is not an array of requirement objects "
                          + "is refused by operation and path")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("\"p\"")]
    [InlineData("""["p"]""")]
    [InlineData("""[{"p":[]},null]""")]
    public void A_wrong_shape_is_refused(string security) =>
        Refused(Operation("/a", security), Shapes + "- get /a");

    [Fact(DisplayName = "[SEC][UC-030] [APIL-131 AC4] every operation with a wrong security shape is named")]
    public void Every_wrong_shape_is_named() =>
        Refused(
            string.Join(
                ",",
                Operation("/a", "{}"),
                Operation("/b", "null", "post"),
                Operation("/c", """["p"]""", "delete"),
                Operation("/d", """[{"p":[]}]""")),
            Shapes + "- get /a\n- post /b\n- delete /c");
}
