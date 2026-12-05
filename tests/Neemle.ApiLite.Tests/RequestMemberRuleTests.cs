using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-61 (TL round 1, B7): the members of a REST request body, as the OpenAPI schema and the generated value checks
// see them, are the public instance properties with a getter that are no indexer, and a value check reads the member
// from generated code, so it needs a getter that code can reach.
[Trait("Layer", "Unit")]
public sealed class RequestMemberRuleTests
{
    private static string Source(string members) => $$"""
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace RequestMembers;

        [ApiController]
        public sealed class RowsController
        {
            [Post("rows")]
            public Task<IResult> Create(Payload body) => Task.FromResult(Results.Ok());
        }

        public sealed class Payload
        {
            public string Name { get; init; } = "";
            {{members}}
        }
        """;

    private static GeneratorCompileHarness.Outcome Run(string members, params IIncrementalGenerator[] generators)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "RequestMembers", Source(members), GeneratorCompileHarness.LoadedAssemblyReferences());
        var run = GeneratorCompileHarness.Run(compilation, generators);
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        return run;
    }

    [Fact(DisplayName = "an indexer on a request body is no property of its OpenAPI schema")]
    public void An_indexer_is_not_published_as_a_property()
    {
        var run = Run("""public string this[int index] => "";""", new OpenApiGenerator());

        var text = run.Text("ApiLite.OpenApi.g.cs");
        Assert.Contains("name", text, StringComparison.Ordinal);
        Assert.DoesNotContain("this[", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an indexer on a body with a configured map property does not break the map's container walk")]
    public void An_indexer_is_skipped_by_the_container_walk()
    {
        var run = Run(
            """
            public string this[int index] => "";
            [McpConfiguredMap] public IReadOnlyDictionary<string, object?> Fields { get; init; } = null!;
            """,
            new OpenApiGenerator());

        var text = run.Text("ApiLite.OpenApi.g.cs");
        Assert.Contains("fields", text, StringComparison.Ordinal);
        Assert.DoesNotContain("this[", text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a configured map property whose getter generated code cannot reach gets no value check that "
                          + "reads it")]
    [InlineData("private get")]
    [InlineData("protected get")]
    [InlineData("private protected get")]
    public void An_unreachable_getter_gets_no_generated_read(string getter)
    {
        var run = Run(
            $$"""
            [McpConfiguredMap] public IReadOnlyDictionary<string, object?> Fields { {{getter}}; init; } = null!;
            """,
            new ApiGenerator());

        var errors = run.Output.GetDiagnostics().Where(d => d.Id == "CS0271").ToArray();
        Assert.True(errors.Length == 0, "the generated code reads a getter it cannot reach: "
            + string.Join(" | ", errors.Select(d => d.GetMessage())));
    }

    [Fact(DisplayName = "a configured map property with a public getter keeps its value check")]
    public void A_public_getter_keeps_its_value_check()
    {
        var run = Run(
            """[McpConfiguredMap] public IReadOnlyDictionary<string, object?> Fields { get; init; } = null!;""",
            new ApiGenerator());

        Assert.Contains("Fields", run.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
    }
}
