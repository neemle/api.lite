using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-119 AC 10: the whole composed document of a fixture that uses only the four attributes there were before the
// rule keywords, pinned before the OpenAPI generator read any of them.
[Trait("Layer", "Unit")]
public sealed class ValidationOpenApiGoldenTests
{
    private const string Fixture = """
        #nullable enable
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Golden
        {
            public sealed record Note([property: MaxLength(5)] string? Text);

            public sealed record Draft(
                [property: Required, MaxLength(10)] string Title,
                [property: Email] string? Mail,
                [property: MinLength(2)] string? Code,
                [property: ApiParam("how many")] int Count,
                Note? Extra/*members*/);

            [ApiController("drafts")]
            public sealed class DraftsController
            {
                [Post("{id}")]
                public Task<Outcome<Note>> Put(
                    [ApiParam("which")] string id, Draft body, [ApiParam("page", Minimum = 1)] int page) => null!;
            }
        }
        """;

    // The composed document of the fixture, its body record given the further members.
    internal static string Document(string members, BuildProperties properties)
    {
        var source = Fixture.Replace("/*members*/", members, StringComparison.Ordinal);
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Golden", source, GeneratorCompileHarness.PlatformReferences()),
            properties, new OpenApiGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var fragments = GeneratorCompileHarness.EmitAndLoad(run).GetTypes()
            .Single(t => t.Name.EndsWith("OpenApi", StringComparison.Ordinal));
        string Constant(string name) =>
            (string)fragments.GetField(name, BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!;
        return OpenApiDocument.Compose(new OpenApiInfo("t", "1"), Constant("Paths"), Constant("Schemas"), []);
    }

    // Each golden is written over several lines and read as one.
    internal static string Line(string lines) => lines.ReplaceLineEndings("");

    internal static readonly string Head = Line(
        """
        {"openapi":"3.0.3","info":{"title":"t","version":"1"},"paths":{"/api/v1/drafts/{id}":{"post":{
        "operationId":"DraftsController_Put","tags":["DraftsController"],"parameters":[
        {"name":"id","in":"path","description":"which","required":true,"schema":{"type":"string"}},
        {"name":"page","in":"query","description":"page","required":true,"schema":{"type":"integer","minimum":1}}
        ],"requestBody":{"required":true,"content":{"application/json":{"schema":{
        "$ref":"#/components/schemas/Draft"}}}},"responses":{"200":{"description":"OK"}}}}},
        "components":{"securitySchemes":{},"schemas":{"Draft":{"type":"object","properties":{
        """);

    internal static readonly string Tail = Line(
        """
        },"required":["title","count"]},"Note":{"type":"object","properties":{"text":{"type":"string"}}}}}}
        """);

    [Fact(DisplayName = "[UC-026] the document of the four attributes, [ApiParam] parameters and a nested type "
                        + "without [Valid], byte for byte")]
    public void The_document_is_pinned() =>
        Assert.Equal(
            Head
            + Line("""
                "title":{"type":"string"},"mail":{"type":"string"},"code":{"type":"string"},
                "count":{"type":"integer"},"extra":{"$ref":"#/components/schemas/Note"}
                """)
            + Tail,
            Document("", BuildProperties.None));
}
