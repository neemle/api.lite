using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class AuthOpenApiMergedPathTests
{
    private const string Get = """{"get":{}}""";

    internal static void Register(string controller, string prefix, string verb, string route)
    {
        var source = "using System.Threading.Tasks; using Microsoft.AspNetCore.Http; namespace Merged" + controller
            + "; [Neemle.ApiLite.ApiController(\"" + prefix + "\")] public class " + controller + " { [Neemle.ApiLite."
            + verb + "(\"" + route + "\")] public Task<IResult> Run() => Task.FromResult(Results.Ok()); }";
        var references = GeneratorCompileHarness.PlatformReferences();
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Merged" + controller, source, references),
            new ApiGenerator(), new OpenApiGenerator(), new RegistrationGenerator());
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
    }

    private static (string Document, string[] Routes) Host(Action register, params IAuthenticationProvider[] providers)
    {
        var served = (Document: "", Routes: Array.Empty<string>());
        Isolated(() =>
        {
            register();
            var routes = Build(o =>
            {
                foreach (var provider in providers) o.Auth.Rest.Use(provider);
            });
            routes.MapApiLite();
            var document = Served(routes).GetAwaiter().GetResult();
            var mapped = routes.DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
                .Select(e => e.RoutePattern.RawText!)
                .Where(r => r != "/openapi.json");
            served = (document, [.. mapped]);
        });
        return served;
    }

    internal static (string Key, string Operations)[] Operations(string document)
    {
        using var parsed = JsonDocument.Parse(document);
        return
        [
            .. parsed.RootElement.GetProperty("paths").EnumerateObject().Select(p => (p.Name, string.Join(
                ",", p.Value.EnumerateObject().Select(o => o.Name + ":" + Named(o.Value))))),
        ];
    }

    private static string Named(JsonElement operation) =>
        operation.TryGetProperty("operationId", out var id) ? id.GetString()! : "written";

    private static void ServedPaths(string paths, string expected) =>
        Assert.Contains(
            "\"paths\":{" + expected + "},\"components\"", Document(Rest(), paths), StringComparison.Ordinal);

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] two assemblies that write one route differently are served as one "
                          + "path item holding both operations")]
    [InlineData("things", "{id:guid}", "Delete", "{id}", "/api/v1/things/{id}", "delete")]
    [InlineData("", "items", "Post", "/items", "/items", "post")]
    [InlineData("", "items/{id}", "Put", "items/{id:guid}", "/items/{id}", "put")]
    [InlineData("things", "{id}", "Delete", "{id}", "/api/v1/things/{id}", "delete")]
    public void Two_assemblies_share_a_path_item(
        string prefix, string first, string verb, string second, string key, string method)
    {
        var (document, routes) = Host(() =>
        {
            Register("First", prefix, "Get", first);
            Register("Second", prefix, verb, second);
        });

        Assert.Equal([(key, "get:First_Run," + method + ":Second_Run")], Operations(document));
        Assert.Equal(2, routes.Length);
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] two assemblies with the same method on one path keep both "
                          + "operations, the later one under a numbered key")]
    [InlineData("things", "{id:int}", "{id:alpha}", "/api/v1/things/{id}")]
    [InlineData("", "items", "/items", "/items")]
    [InlineData("", "items", "items", "/items")]
    public void The_same_method_twice_keeps_both(string prefix, string first, string second, string key)
    {
        var (document, routes) = Host(() =>
        {
            Register("First", prefix, "Get", first);
            Register("Second", prefix, "Get", second);
        });

        Assert.Equal([(key, "get:First_Run"), (key + "#2", "get:Second_Run")], Operations(document));
        Assert.Equal(2, routes.Length);
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-131 AC5] a hand-written path item joins the generated one of the same "
                        + "path, and both operations name the provider")]
    public void A_hand_written_item_joins_a_generated_one()
    {
        var (document, _) = Host(
            () =>
            {
                ApiLiteRegistry.Register(Paths(Operation("/items", Marker, "post")));
                Register("First", "", "Get", "items");
            },
            Bearer("p"));

        Assert.Equal([("/items", "post:written,get:First_Run")], Operations(document));
        Assert.Contains("\"/items\":{\"post\":{\"security\":[{\"p\":[]}],", document, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] a path item whose member holds for all its operations is not "
                          + "merged with another")]
    [InlineData("parameters")]
    [InlineData("servers")]
    [InlineData("$ref")]
    public void A_member_for_the_whole_item_keeps_it_apart(string member)
    {
        var bound = "{\"" + member + "\":[],\"post\":{}}";

        ServedPaths("\"/a\":" + Get + ",\"/a\":" + bound, "\"/a\":" + Get + ",\"/a#2\":" + bound);
        ServedPaths("\"/a\":" + bound + ",\"/a\":" + Get, "\"/a\":" + bound + ",\"/a#2\":" + Get);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC8] path items that share a member other than a method are not "
                        + "merged")]
    public void A_shared_member_that_is_no_method_keeps_them_apart()
    {
        const string First = """{"summary":"first","get":{}}""";
        const string Second = """{"summary":"second","post":{}}""";

        ServedPaths("\"/a\":" + First + ",\"/a\":" + Second, "\"/a\":" + First + ",\"/a#2\":" + Second);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a numbered key skips a key that a fragment already holds")]
    public void A_numbered_key_is_free() => ServedPaths(
        "\"/a\":" + Get + ",\"/a\":" + Get + ",\"/a#2\":" + Get + ",\"/a\":" + Get,
        "\"/a\":" + Get + ",\"/a#3\":" + Get + ",\"/a#2\":" + Get + ",\"/a#4\":" + Get);

    [Theory(DisplayName = "[UC-030] [APIL-131 AC5] a path item that is not an object is kept as written, under a "
                          + "key of its own")]
    [InlineData("""
                "/a":{"get":{}},"/a":[1]
                """, """
                "/a":{"get":{}},"/a#2":[1]
                """)]
    [InlineData("""
                "/a":null,"/a":{"get":{}}
                """, """
                "/a":null,"/a#2":{"get":{}}
                """)]
    public void A_value_that_is_no_object_stands_alone(string paths, string expected) => ServedPaths(paths, expected);

    [Fact(DisplayName = "[UC-030] [APIL-131 AC5] fragments with no path written twice are served byte for byte")]
    public void No_shared_path_changes_nothing()
    {
        const string Spaced = """
            "\/a" : {"get" : {}} ,  "/b":{ }
            """;

        ServedPaths(Spaced, Spaced);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC5] merged path items keep every operation byte for byte")]
    public void Merged_operations_are_kept_as_written() => ServedPaths(
        """
        "/a" : {"get" : {"summary" : "a\/b"}} , "/b" : { } , "\/a":{"post":{ }}
        """,
        """
        "/a":{"get":{"summary" : "a\/b"},"post":{ }},"/b":{ }
        """);

    [Fact(DisplayName = "[SEC][UC-030] [APIL-131 AC4] the start-up check names a refused operation by the key it is "
                        + "served under")]
    public void A_numbered_key_is_named() => Isolated(() =>
    {
        var operation = Operation("/a", """[{"ghost":[]}]""");
        ApiLiteRegistry.Register(Paths(operation + "," + operation));
        var routes = Build(o => o.Auth.Rest.Use(Bearer("p")));

        var thrown = Assert.Throws<InvalidOperationException>(() => routes.MapApiLite());

        Assert.EndsWith(
            "- get /a names the security scheme 'ghost'\n- get /a#2 names the security scheme 'ghost'",
            thrown.Message,
            StringComparison.Ordinal);
    });
}
