using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-61: what an action parameter is bound from is decided in one place (ParameterRoles), and what an MCP body shape
// is in one place (McpToolGenerator.BodyShapeOf). The endpoint generator, the OpenAPI generator, the parameter
// documentation check and the body graph ask those, so the tests pin the answers and that the callers agree with them.
[Trait("Layer", "Unit")]
public sealed class ParameterRolesTests
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace Probe;

        public sealed record Shape(string Name, int Count);
        public sealed class Loose { public string? X { get; set; } }

        [ApiController]
        public sealed class Things
        {
            [Post("things/{id}")]
            public Task Act(
                [CurrentUser] Guid user, [CurrentPat] string pat, HttpContext context, Guid id, string? filter,
                IReadOnlyList<string> many, Shape body, Loose loose) => Task.CompletedTask;

            [Post("twice/{id}")]
            public Task Twice([CurrentUser] Guid id, [CurrentPat] HttpContext context) => Task.CompletedTask;

            [McpTool("things.shape")]
            public Task Tool(
                Guid id, Guid? scope, IReadOnlySet<string> names, Clearable<Guid> clear, Shape shape, Loose loose,
                int number, Clearable<string> refused) => Task.CompletedTask;
        }
        """;

    private static (Compilation Compilation, INamedTypeSymbol Things) Compile()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ParameterRoles", Source, GeneratorCompileHarness.LoadedAssemblyReferences(),
            doesNotCompile: new GeneratorCompileHarness.Uncompilable(
                "parameter refused is a Clearable<string>, which the runtime's constraint refuses",
                "CS0453 The type 'string' must be a non-nullable value type"));
        return (compilation, compilation.GetTypeByMetadataName("Probe.Things")!);
    }

    private static IParameterSymbol Parameter(INamedTypeSymbol things, string method, string name) =>
        things.GetMembers(method).OfType<IMethodSymbol>().Single().Parameters.Single(p => p.Name == name);

    [Theory(DisplayName = "an action parameter's role is the caller, the token, the request, a route token, a query "
                          + "value, and the body for what is left")]
    [InlineData("user", "Current")]
    [InlineData("pat", "Pat")]
    [InlineData("context", "Context")]
    [InlineData("id", "Route")]
    [InlineData("filter", "Query")]
    [InlineData("many", "Query")]
    [InlineData("body", "Body")]
    [InlineData("loose", "Body")]
    public void The_role_follows_the_precedence(string parameter, string expected)
    {
        var (_, things) = Compile();

        var role = ParameterRoles.Of(Parameter(things, "Act", parameter), ["id"]);

        Assert.Equal(expected, role.ToString());
        Assert.Equal(
            expected == nameof(ParameterRole.Body),
            ApiGenerator.IsBodyParameter(Parameter(things, "Act", parameter), ["id"]));
    }

    [Theory(DisplayName = "the caller and the token outrank a route token of the same name and the request type")]
    [InlineData("id", "Current")]
    [InlineData("context", "Pat")]
    public void The_caller_and_the_token_come_first(string parameter, string expected)
    {
        var (_, things) = Compile();

        var role = ParameterRoles.Of(Parameter(things, "Twice", parameter), ["id"]);

        Assert.Equal(expected, role.ToString());
    }

    [Fact(DisplayName = "a token of the route outranks the query and the body, and a missing one does not")]
    public void A_route_token_decides_before_the_type()
    {
        var (_, things) = Compile();
        var filter = Parameter(things, "Act", "filter");
        var body = Parameter(things, "Act", "body");

        Assert.Equal(ParameterRole.Route, ParameterRoles.Of(filter, ["filter"]));
        Assert.Equal(ParameterRole.Route, ParameterRoles.Of(body, ["body"]));
        Assert.Equal(ParameterRole.Query, ParameterRoles.Of(filter, []));
    }

    [Theory(DisplayName = "an MCP body shape is a type no single argument binds that has a positional constructor")]
    [InlineData("shape", true)]
    [InlineData("loose", false)]
    [InlineData("id", false)]
    [InlineData("scope", false)]
    [InlineData("number", false)]
    [InlineData("names", false)]
    [InlineData("clear", false)]
    [InlineData("refused", false)]
    public void Body_shapes_are_decided_in_one_place(string parameter, bool isShape)
    {
        var (_, things) = Compile();
        var binder = new McpToolGenerator(ApiLiteBindings.Default);

        var shape = binder.BodyShapeOf(Parameter(things, "Tool", parameter).Type);

        Assert.Equal(isShape, shape is not null);
        if (isShape) Assert.Equal("Probe.Shape", shape!.ToDisplayString());
    }

    [Fact(DisplayName = "the body graph holds the types the roles and the shape predicate name: the bodies of the "
                        + "action and the shape of the tool")]
    public void The_body_graph_asks_the_same_predicates()
    {
        var (compilation, _) = Compile();

        var graph = BodyGraph.Of(compilation, ApiLiteBindings.Default, []);

        var codec = graph.CodecRoots.Select(t => t.ToDisplayString()).ToArray();
        Assert.Contains("Probe.Shape", codec);
        Assert.Contains("Probe.Loose", codec);
        Assert.Equal(["Probe.Shape"], graph.McpShapes.Select(t => t.ToDisplayString()).ToArray());
    }
}
