using System.Text.Json;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, information integrity of what is served anonymously: the OpenAPI document tells a client which
// route parameters an operation has, read with the same brace-depth reader as the gate. A constraint that holds braces
// still yields its path parameter, and a name inside a constraint yields none, so the contract matches the route.
[Trait("Layer", "Integration")]
public sealed class SecRouteTokenOpenApiTests
{
    // The rows with an unescaped inner brace ({3}, {b}, {1}) are scanner-only: ASP.NET Core refuses such a template, and
    // the reader still names what it sees so that a refusal cannot hide a token. The doubled-brace rows are the forms
    // ASP.NET Core accepts.
    public static TheoryData<string, string> Routes => new()
    {
        { "things/{id:regex(^[0-9]{3}$)}", "id" },
        { "things/{id:regex(^[0-9]{{3}}$)}", "id" },
        { "things/{page=1}/{size=a{b}c}", "page,size" },
        { "things/{page=1}/{size=a{{b}}c}", "page,size" },
        { "things/{a:regex(^{1}{tenantId}$)}", "a" },
        { "things/{a:regex(^{{1}}{{tenantId}}$)}", "a" },
        { "things/{{tenantId}}/{ok}", "ok" },
        { "things/{*rest}", "rest" },
        { "things/{**rest}", "rest" },
    };

    [Theory(DisplayName = "[SEC][UC-007] the OpenAPI operation declares exactly the path parameters the route "
                          + "template holds, read by brace depth: none invented from a constraint or a literal")]
    [MemberData(nameof(Routes))]
    public void The_document_declares_the_path_parameters_of_the_template(string route, string expected)
    {
        var operation = Operation(route);

        var names = operation.TryGetProperty("parameters", out var parameters)
            ? parameters.EnumerateArray()
                .Where(p => p.GetProperty("in").GetString() == "path")
                .Select(p => p.GetProperty("name").GetString())
            : [];
        Assert.Equal(expected, string.Join(",", names));
    }

    [Fact(DisplayName = "[SEC][UC-007] a method parameter that names a route token in another case is that route "
                        + "parameter, so the document declares it once, as a path parameter and not as a query one")]
    public void A_parameter_in_another_case_than_its_token_is_a_path_parameter()
    {
        var operation = Operation("things/{ID}", "Guid id");

        var declared = operation.GetProperty("parameters").EnumerateArray()
            .Select(p => p.GetProperty("in").GetString() + ":" + p.GetProperty("name").GetString());
        Assert.Equal("path:ID", Assert.Single(declared));
    }

    [Fact(DisplayName = "[SEC][UC-007] the description of a method parameter that names a route token in another case "
                        + "is the description of that path parameter, so the contract does not lose what it says")]
    public void A_path_parameter_in_another_case_keeps_its_description()
    {
        var operation = Operation("things/{ID}", "[ApiParam(\"the thing to read\")] Guid id");

        var declared = Assert.Single(operation.GetProperty("parameters").EnumerateArray());
        Assert.Equal("path", declared.GetProperty("in").GetString());
        Assert.Equal("the thing to read", declared.GetProperty("description").GetString());
    }

    private static JsonElement Operation(string route, string parameters = "")
    {
        var source = "using System; using System.Threading.Tasks; using Microsoft.AspNetCore.Http; "
            + "using Neemle.ApiLite; namespace SecRouteDoc; [ApiController(\"\")] public class C { [Get(\"" + route
            + "\")] [Authorize] public Task<IResult> Get(" + parameters + ") => Task.FromResult(Results.Ok()); }";
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecRouteDoc", source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new OpenApiGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        var document = JsonDocument.Parse(SecOpenApi.Document(GeneratorCompileHarness.EmitAndLoad(run)));
        var path = Assert.Single(document.RootElement.GetProperty("paths").EnumerateObject());
        return path.Value.GetProperty("get").Clone();
    }
}
