using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class AuthOpenApiSchemaNameTests
{
    private const string Sku = "public string Sku { get; set; }";
    private const string Email = "public string Email { get; set; }";
    private const string Note = "public string Note { get; set; }";
    private const string Ref = "#/components/schemas/";

    private const string Result = "public System.Threading.Tasks.Task<Microsoft.AspNetCore.Http.IResult>";

    private static string Body(string space, string member, string name = "Request") =>
        "namespace " + space + " { public class " + name + " { " + member + " } } ";

    private static string Controller(string space, params (string Route, string Body)[] actions) =>
        "namespace " + space + " { [Neemle.ApiLite.ApiController(\"\")] public class C { " + string.Join(
            " ",
            actions.Select((a, i) => "[Neemle.ApiLite.Post(\"" + a.Route + "\")] " + Result + " A" + i + "("
                + a.Body + " body) => System.Threading.Tasks.Task.FromResult("
                + "Microsoft.AspNetCore.Http.Results.Ok());"))
        + " } }";

    private static Assembly Generate(string name, string source)
    {
        var references = GeneratorCompileHarness.PlatformReferences();
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name, source, references),
            new ApiGenerator(), new OpenApiGenerator(), new RegistrationGenerator());
        return GeneratorCompileHarness.EmitAndLoad(run);
    }

    private static void Register(string name, string source) =>
        RuntimeHelpers.RunModuleConstructor(Generate(name, source).ManifestModule.ModuleHandle);

    private static string Served(Action register)
    {
        var document = "";
        Isolated(() =>
        {
            register();
            var routes = Build(_ => { });
            routes.MapApiLite();
            document = AuthOpenApiFixtures.Served(routes).GetAwaiter().GetResult();
        });
        return document;
    }

    private static JsonDocument Strict(string document) =>
        JsonDocument.Parse(document, new JsonDocumentOptions { AllowDuplicateProperties = false });

    private static string[] Bodies(string document)
    {
        using var parsed = Strict(document);
        var schemas = parsed.RootElement.GetProperty("components").GetProperty("schemas");
        return
        [
            .. parsed.RootElement.GetProperty("paths").EnumerateObject().Select(p =>
            {
                var content = p.Value.GetProperty("post").GetProperty("requestBody").GetProperty("content");
                var schema = content.GetProperty("application/json").GetProperty("schema");
                var name = schema.GetProperty("$ref").GetString()![Ref.Length..];
                var members = schemas.GetProperty(name).GetProperty("properties").EnumerateObject();
                return p.Name + "=" + name + ":" + string.Join(",", members.Select(m => m.Name));
            }),
        ];
    }

    private static string Names(string document)
    {
        using var parsed = Strict(document);
        var schemas = parsed.RootElement.GetProperty("components").GetProperty("schemas");
        return string.Join(",", schemas.EnumerateObject().Select(s => s.Name));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] body types of one assembly that share a simple name are published "
                        + "under names of their own, in the order of their full names")]
    public void Each_body_type_has_its_shape()
    {
        var source = Body("Users", Email) + Body("Orders", Sku) + Controller(
            "Host", ("users", "Users.Request"), ("orders", "Orders.Request"), ("again", "Users.Request"));

        var document = SecOpenApi.Document(Generate("Names", source));

        Assert.Equal(
            ["/users=Request_2:email", "/orders=Request:sku", "/again=Request_2:email"], Bodies(document));
        Assert.Equal("Request_2,Request", Names(document));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a numbered schema name skips the simple name of another body type")]
    public void A_numbered_name_is_free()
    {
        var source = Body("Users", Email) + Body("Orders", Sku) + Body("Notes", Note, "Request_2") + Controller(
            "Host", ("users", "Users.Request"), ("orders", "Orders.Request"), ("notes", "Notes.Request_2"));

        var document = SecOpenApi.Document(Generate("Names", source));

        Assert.Equal(
            ["/users=Request_3:email", "/orders=Request:sku", "/notes=Request_2:note"], Bodies(document));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] two constructions of one generic body type are two schemas")]
    public void Each_construction_has_its_schema()
    {
        var source = "namespace G { public class Box<T> { public T Value { get; set; } } } "
            + Controller("Host", ("numbers", "G.Box<int>"), ("texts", "G.Box<string>"));

        var document = SecOpenApi.Document(Generate("Names", source));

        Assert.Equal(["/numbers=Box:value", "/texts=Box_2:value"], Bodies(document));
        Assert.Contains(
            "\"Box_2\":{\"type\":\"object\",\"properties\":{\"value\":{\"type\":\"string\"}},\"required\":[\"value\"]}",
            document);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] configured-map points of two same-named types name the published "
                        + "schemas")]
    public void Configured_maps_name_the_published_schema()
    {
        const string Map = "[Neemle.ApiLite.McpConfiguredMap] public "
            + "System.Collections.Generic.IReadOnlyDictionary<string, object> Fields { get; set; }";
        var source = Body("Users", Map) + Body("Orders", Map)
            + Controller("Host", ("users", "Users.Request"), ("orders", "Orders.Request"));
        var openApi = Generate("Names", source).GetTypes()
            .Single(t => t.Name.EndsWith("OpenApi", StringComparison.Ordinal));

        var points = OpenApiDocument.ConfiguredMapPoints(
            [(string)openApi.GetField("ConfiguredMaps")!.GetRawConstantValue()!]);

        Assert.Equal(["Request_2", "Request"], points.Select(p => p.Schema));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] served schemas of two assemblies that share a name keep each "
                          + "reference on its own shape")]
    [InlineData(Sku, Email, "/a=Request:sku|/b=Request_2:email", "Request,Request_2")]
    [InlineData(Sku, Sku, "/a=Request:sku|/b=Request:sku", "Request")]
    public void Two_assemblies_keep_their_shapes(string first, string second, string bodies, string names)
    {
        var document = Served(() =>
        {
            Register("First", Body("One", first) + Controller("First", ("a", "One.Request")));
            Register("Second", Body("Two", second) + Controller("Second", ("b", "Two.Request")));
        });

        Assert.Equal(bodies, string.Join("|", Bodies(document)));
        Assert.Equal(names, Names(document));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a third assembly with the shape of the second takes its name")]
    public void An_equal_shape_reuses_the_name()
    {
        var document = Served(() =>
        {
            Register("First", Body("One", Sku) + Controller("First", ("a", "One.Request")));
            Register("Second", Body("Two", Email) + Controller("Second", ("b", "Two.Request")));
            Register("Third", Body("Three", Email) + Controller("Third", ("c", "Three.Request")));
        });

        Assert.Equal(["/a=Request:sku", "/b=Request_2:email", "/c=Request_2:email"], Bodies(document));
        Assert.Equal("Request,Request_2", Names(document));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a renamed schema does not take a name its own assembly states, and "
                        + "references are not renamed twice")]
    public void A_rename_is_not_chained()
    {
        var document = Served(() =>
        {
            Register("First", Body("One", Sku) + Controller("First", ("a", "One.Request")));
            Register("Second", Body("Two", Email) + Body("Two", Note, "Request_2")
                + Controller("Second", ("b", "Two.Request"), ("c", "Two.Request_2")));
        });

        Assert.Equal(["/a=Request:sku", "/b=Request_3:email", "/c=Request_2:note"], Bodies(document));
    }

    private static string Schemas(params string[] fragments) => ApiLiteExtensions.OpenApiDocument(
        Rest(), [.. fragments.Select((f, i) => new ApiLiteModule("m" + i, _ => { }, "", f))]);

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] served schemas with no name stated twice are joined byte for byte")]
    public void Distinct_names_change_nothing() => Assert.Contains(
        """
        "schemas":{"A" : {},  "B":{ },"\/C":{}}
        """,
        Schemas("""
                "A" : {},  "B":{ }
                """, "", """
                "\/C":{}
                """),
        StringComparison.Ordinal);

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] a schema fragment that cannot be read is served as written")]
    [InlineData("not json")]
    [InlineData("""
                "\ud800":{}
                """)]
    public void What_cannot_be_read_is_only_joined(string unreadable) => Assert.Contains(
        "\"schemas\":{\"R\":{\"a\":1}," + unreadable + ",\"R_2\":{\"a\":2}}",
        Schemas("\"R\":{\"a\":1}", unreadable, "\"R\":{\"a\":2}"),
        StringComparison.Ordinal);

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a reference to a name its module does not state is left as written")]
    public void A_dangling_reference_stays() => Assert.Contains(
        "\"schemas\":{\"R\":{\"$ref\":\"#/components/schemas/Gone\"},\"R_2\":{\"a\":2}}",
        Schemas("\"R\":{\"$ref\":\"#/components/schemas/Gone\"}", "\"R\":{\"a\":2}"),
        StringComparison.Ordinal);
}
