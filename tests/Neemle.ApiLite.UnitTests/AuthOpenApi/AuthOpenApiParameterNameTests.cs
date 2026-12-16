using System.Runtime.CompilerServices;
using System.Text.Json;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class AuthOpenApiParameterNameTests
{
    private static void Register(string name, string actions)
    {
        var methods = actions.Split(' ').Select(a => a.Split(':')).Select((a, i) =>
            "[Neemle.ApiLite." + a[0] + "(\"" + a[1] + "\")] public Task<IResult> A" + i
            + "() => Task.FromResult(Results.Ok());");
        var source = "using System.Threading.Tasks; using Microsoft.AspNetCore.Http; namespace " + name
            + " { [Neemle.ApiLite.ApiController(\"\")] public class C { " + string.Join(" ", methods) + " } }";
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name, source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new OpenApiGenerator(), new RegistrationGenerator());
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
    }

    private static string[] Documents(string[] assemblies)
    {
        var served = "";
        var composed = "";
        Isolated(() =>
        {
            for (var i = 0; i < assemblies.Length; i++) Register("Part" + i, assemblies[i]);
            var routes = Build(_ => { });
            routes.MapApiLite();
            served = Served(routes).GetAwaiter().GetResult();
            var modules = ApiLiteRegistry.Modules;
            composed = OpenApiDocument.Compose(
                new OpenApiInfo("t", "1"), OpenApiDocument.Merge([.. modules.Select(m => m.OpenApiPaths)]), "", []);
        });
        return [served, composed];
    }

    private static string Declared(string document)
    {
        using var parsed = JsonDocument.Parse(
            document, new JsonDocumentOptions { AllowDuplicateProperties = false });
        return string.Join("|", parsed.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(p => p.Value.EnumerateObject().Select(o => p.Name + " " + o.Name + " " + Parameters(o.Value))));
    }

    private static string Parameters(JsonElement operation) => string.Join(
        ",", operation.GetProperty("parameters").EnumerateArray().Select(p => p.GetProperty("name").GetString()));

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] routes that differ only in parameter names are one path, and "
                          + "every operation names the parameters of its key")]
    [InlineData("/pets/{id} get id|/pets/{id} delete id", "Get:pets/{id} Delete:pets/{name}")]
    [InlineData("/users/{id} get id|/users/{id} delete id", "Get:users/{id}", "Delete:users/{userId}")]
    [InlineData("/users/{id} get id|/users/{id}#2 get id", "Get:users/{id}", "Get:users/{userId}")]
    [InlineData("/pets/{id} get id|/pets/{id}#2 get id", "Get:pets/{id} Get:pets/{name}")]
    [InlineData("/a/{x}/{y} get x,y|/a/{x}/{y} delete x,y", "Get:a/{x}/{y} Delete:a/{y}/{x}")]
    [InlineData("/a/{{b}}/{c} get c|/a/{{b}}/{c} delete c", "Get:a/{{b}}/{c}", "Delete:a/{{b}}/{d}")]
    [InlineData("/b/{x}/{y} get x,y|/b/{x}/{y} delete x,y", "Get:b/{x}/{y} Delete:b/{x}/{z}")]
    public void One_templated_path_has_one_key(string expected, params string[] assemblies)
    {
        foreach (var document in Documents(assemblies))
        {
            Assert.Equal(expected, Declared(document));
            Assert.Empty(OpenApiValidator.Validate(document).Findings);
        }
    }

    private const string Path = """{"name":"y","in":"path"}""";
    private const string Moved = """{"name":"x","in":"path"}""";
    private const string Query = """{"name":"y","in":"query"}""";

    private const string Kept = """
        {"in":1,"name":"y"},{"in":"path","name":2},{"in":"path","name":"z"}],
        """;

    private const string Others = """
        "summary":"y"},"put":{"parameters":{}},"delete":[],
        """;

    private const string Extension = """
        "x-y":{"parameters":[{"name":"y","in":"path"}]}}
        """;

    private const string Rest =
        "\"post\":{\"parameters\":[{\"in\":\"path\",\"name\":\"y\"}," + Kept + Others + Extension;

    private const string RestMoved =
        "\"post\":{\"parameters\":[{\"in\":\"path\",\"name\":\"x\"}," + Kept + Others + Extension;

    [Fact(DisplayName = "[UC-030] [APIL-131 AC5] in a hand-written item that joins another, only the path parameters "
                        + "of the item and of its operations are renamed")]
    public void Only_path_parameters_are_renamed()
    {
        const string First = """
            "/a/{x}":{"get":{}}
            """;
        const string Second = "\"/a/{y}\":{\"parameters\":[" + Path + "," + Query + ",{\"name\":\"y\"},1]," + Rest;
        const string Renamed = "\"/a/{x}\":{\"get\":{}},\"/a/{x}#2\":{\"parameters\":[" + Moved + "," + Query
            + ",{\"name\":\"y\"},1]," + RestMoved;

        Assert.Equal(Renamed, OpenApiDocument.Merge([First, Second]));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC5] a hand-written value that names no parameter list is kept")]
    [InlineData("{x}", """
                "/a/{y}":[1]
                """, """
                "/a/{x}":{"get":{}},"/a/{x}#2":[1]
                """)]
    [InlineData("{x}/{z}", """
                "/a/{y}/{y}":{"post":{}}
                """, """
                "/a/{x}/{z}":{"get":{},"post":{}}
                """)]
    [InlineData("{x}/{z}", """
                "/a/{x}/{y}":{"post":{"parameters":[{"name":"x","in":"path"},{"name":"y","in":"path"}]}}
                """, """
                "/a/{x}/{z}":{"get":{},"post":{"parameters":[{"name":"x","in":"path"},{"name":"z","in":"path"}]}}
                """)]
    public void What_is_no_item_is_kept(string first, string second, string written) => Assert.Equal(
        written, OpenApiDocument.Merge(["\"/a/" + first + "\":{\"get\":{}}", second]));

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] only a closed, named brace expression is read as a parameter")]
    [InlineData("/a/{id", "/a/{key", "/a/{id|/a/{key")]
    [InlineData("/a/{{x}}", "/a/{{y}}", "/a/{{x}}|/a/{{y}}")]
    [InlineData("/a/{}", "/a/{x}", "/a/{}")]
    [InlineData("/a/{b{c}", "/a/{b{d}", "/a/{b{c}")]
    public void Only_expressions_are_parameters(string first, string second, string keys)
    {
        var merged = OpenApiDocument.Merge(
            ["\"" + first + "\":{\"get\":{}}", "\"" + second + "\":{\"post\":{}}"]);

        using var parsed = JsonDocument.Parse("{" + merged + "}");
        Assert.Equal(keys, string.Join("|", parsed.RootElement.EnumerateObject().Select(p => p.Name)));
    }
}
