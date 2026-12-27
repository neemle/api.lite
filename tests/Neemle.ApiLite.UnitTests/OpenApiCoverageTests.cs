using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the OpenAPI document the generator writes for what a controller declares that the
// other rows of the suite do not: a route written as null, a body that is any JSON, the scalar types of query values,
// and a body member that is any JSON. The generated constants are read back from the compiled output.
[Trait("Layer", "Unit")]
public sealed class OpenApiCoverageTests
{
    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.JsonLite;
        namespace O
        {
            public sealed class Doc { public string? Name { get; set; } public JsonLiteValue Any { get; set; }
                public int[]? Numbers { get; set; } public System.Collections.Generic.List<int>? Bag { get; set; } }
            public sealed class Skipped { public string? WriteOnly { set { } } public int Count { get; set; } }

            [ApiController("things")]
            public sealed class Things
            {
                [Get(null!)] public Task Root() => Task.CompletedTask;
                [Post("any")] public Task Anything(JsonLiteValue body) => Task.CompletedTask;
                [Post("doc")] public Task Document(Doc doc) => Task.CompletedTask;
                [Put("again")] public Task Again(Skipped skipped, Skipped second) => Task.CompletedTask;
                [Get("q")]
                public Task Query(
                    bool b, long l, double d, decimal m, float f, int? n, int i, DateTime t, string s) =>
                    Task.CompletedTask;
            }
        }
        """;

    private static string Constant(string name)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "OpenApiCoverage", Source, GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new OpenApiGenerator());
        var type = GeneratorCompileHarness.EmitAndLoad(run).GetTypes()
            .Single(t => t.Name.EndsWith("OpenApi", StringComparison.Ordinal));
        return (string)type.GetField(name)!.GetRawConstantValue()!;
    }

    [Fact(DisplayName = "a route written as null is the controller's own route, and a body that is any JSON is "
                        + "declared with an open schema and no component")]
    public void A_null_route_and_an_open_body()
    {
        var paths = Constant("Paths");

        Assert.Contains("\"/api/v1/things\":{\"get\":{\"operationId\":\"Things_Root\"", paths);
        Assert.Contains(
            "\"requestBody\":{\"required\":true,\"content\":{\"application/json\":{\"schema\":{}}}}", paths);
        Assert.Contains("\"$ref\":\"#/components/schemas/Doc\"", paths);
    }

    [Fact(DisplayName = "a query value is an integer, a number, a boolean or a string by its type, a nullable one by "
                        + "the type it wraps, and absent only when it may be")]
    public void Query_values_are_typed()
    {
        var paths = Constant("Paths");

        foreach (var (name, type, required) in new[]
                 {
                     ("b", "boolean", true), ("l", "integer", true), ("d", "number", true), ("m", "number", true),
                     ("f", "number", true), ("n", "integer", false), ("i", "integer", true), ("t", "string", true),
                     ("s", "string", true),
                 })
            Assert.Contains(
                $"{{\"name\":\"{name}\",\"in\":\"query\",\"required\":{(required ? "true" : "false")},"
                + $"\"schema\":{{\"type\":\"{type}\"}}}}", paths);
    }

    [Fact(DisplayName = "a body member that is any JSON is declared with no type, and a member that cannot be read "
                        + "is left out of the schema")]
    public void Body_members_are_declared_by_what_is_readable()
    {
        var schemas = Constant("Schemas");

        Assert.Contains(
            "\"Doc\":{\"type\":\"object\",\"properties\":{\"name\":{\"type\":\"string\"},\"any\":{},"
            + "\"numbers\":{\"type\":\"array\",\"items\":{\"type\":\"integer\"}},"
            + "\"bag\":{\"type\":\"array\",\"items\":{\"type\":\"integer\"}}}}", schemas);
        Assert.Contains(
            "\"Skipped\":{\"type\":\"object\",\"properties\":{\"count\":{\"type\":\"integer\"}},"
            + "\"required\":[\"count\"]}",
            schemas);
    }

    [Theory(DisplayName = "a member name is camelCased by its first letter, and an empty name stays empty")]
    [InlineData("", "")]
    [InlineData("A", "a")]
    [InlineData("Name", "name")]
    [InlineData("already", "already")]
    [InlineData("URL", "uRL")]
    public void Camel_case_follows_the_first_letter(string name, string expected) =>
        Assert.Equal(expected, Casing.Camel(name));
}
