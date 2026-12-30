using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class CurrentPatRestBindingTests
{

    [Fact(DisplayName = "a [CurrentPat] parameter on a verb-carrying action binds to null, and is never read "
                        + "out of the request body")]
    public void A_current_pat_parameter_binds_to_null_rather_than_from_the_body()
    {
        var code = Endpoints("""[Get("things")]""",
            "Read([CurrentUser] System.Guid userId, [CurrentPat] Neemle.ApiLite.Pat? pat)");

        Assert.Contains("global::Neemle.ApiLite.Pat? pat = default!;", code, StringComparison.Ordinal);
        Assert.DoesNotContain("JsonLiteHttp.ReadBodyAsync", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ctx.Request.Query", code, StringComparison.Ordinal);
        Assert.Contains("__c.Read(__cu_guid, pat)", code, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a NON-nullable [CurrentPat] on a verb-carrying action is APILITE016, because REST has "
                        + "no token to bind and the generator would hand it null against its declared type")]
    public void A_non_nullable_current_pat_is_refused()
    {
        var diagnostics = Diagnose(Probe("""[Get("things")]""",
            "Read([CurrentUser] System.Guid userId, [CurrentPat] Neemle.ApiLite.Pat pat)"));

        var reported = diagnostics.Single(d => d.Id == "APILITE016");
        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.Contains("the REST pipeline authenticates with a JWT", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the OpenAPI document does not turn a [CurrentPat] parameter into a requestBody — a "
                        + "token nobody sends is not a schema anybody posts")]
    public void The_openapi_document_does_not_publish_the_token_as_a_body()
    {
        var doc = OpenApi("""[Get("things")]""",
            "Read([CurrentUser] System.Guid userId, [CurrentPat] Neemle.ApiLite.Pat? pat)");

        Assert.DoesNotContain("requestBody", doc, StringComparison.Ordinal);
        Assert.DoesNotContain("schemas/Pat", doc, StringComparison.Ordinal);
        Assert.DoesNotContain(@"\""Pat\"":{", doc, StringComparison.Ordinal);
        Assert.Contains("public const string Schemas = \"\";", doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a nullable-Guid ROUTE token binds through TryParse, so an unreadable segment is the "
                        + "SAME null the MCP binder gives an unreadable optional Guid argument")]
    public void A_nullable_guid_route_token_binds_through_tryparse()
    {
        var code = Endpoints("""[Delete("things/{id}")]""",
            "Retire([CurrentUser] System.Guid userId, System.Guid? id)");

        Assert.Contains(
            "var id = global::System.Guid.TryParse(ctx.Request.RouteValues[\"id\"]?.ToString() ?? \"\", "
            + "out var __rt_id) ? __rt_id : (global::System.Guid?)null;",
            code, StringComparison.Ordinal);
        Assert.DoesNotContain("ctx.Request.Query", code, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "both new bindings emit legal C# — an endpoint carrying a [CurrentPat] token and a "
                        + "nullable-Guid route token compiles")]
    public void Both_new_bindings_compile()
    {
        var source = Probe("""[Delete("things/{scopeId}/entries/{id}")]""",
            "Retire([CurrentUser] System.Guid userId, [CurrentPat] Neemle.ApiLite.Pat? pat, "
            + "System.Guid scopeId, System.Guid? id, string? note)");

        GeneratorCompileHarness.NewDriver(new ApiGenerator())
            .RunGeneratorsAndUpdateCompilation(Compile(source), out var output, out _);

        var generated = output.SyntaxTrees
            .Single(t => t.FilePath.EndsWith("ApiLite.Endpoints.g.cs", StringComparison.Ordinal));

        var errors = output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree == generated)
            .Select(d => d.Id + " " + d.GetMessage() + " @ " + d.Location.GetLineSpan().StartLinePosition)
            .ToArray();

        Assert.Empty(errors);
    }

    [Fact(DisplayName = "an [ApiParam] on a [CurrentPat] parameter is APILITE011 — the token is published by "
                        + "neither surface, so a description there reaches nobody")]
    public void An_apiparam_on_the_token_is_inert()
    {
        var diagnostics = Diagnose(Probe("""[Get("things")]""",
            "Read([CurrentUser] System.Guid userId, [CurrentPat][ApiParam(\"the caller's token\")] Neemle.ApiLite.Pat? pat)"));

        var reported = diagnostics.Single(d => d.Id == "APILITE011");
        Assert.Contains("the token that authenticated the call", reported.GetMessage(), StringComparison.Ordinal);
    }


    private static string Probe(string actionAttributes, string signature) => $$"""
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace CurrentPatProbe;

        [ApiController(Versioned = true)]
        public class ProbeController
        {
            {{actionAttributes}}
            public System.Threading.Tasks.Task<IResult> {{signature}} =>
                System.Threading.Tasks.Task.FromResult(Results.Ok());
        }

        public partial class ProbeJson : System.Text.Json.Serialization.JsonSerializerContext
        {
        }
        """;

    private static string Endpoints(string actionAttributes, string signature) =>
        Generate(new ApiGenerator(), "ApiLite.Endpoints.g.cs", Probe(actionAttributes, signature));

    private static string OpenApi(string actionAttributes, string signature) =>
        Generate(new OpenApiGenerator(), "ApiLite.OpenApi.g.cs", Probe(actionAttributes, signature));

    private static Diagnostic[] Diagnose(string source)
    {
        GeneratorCompileHarness.NewDriver(new ApiGenerator())
            .RunGeneratorsAndUpdateCompilation(Compile(source), out _, out var diagnostics);
        return diagnostics.ToArray();
    }

    private static string Generate(IIncrementalGenerator generator, string fileName, string source)
    {
        GeneratorCompileHarness.NewDriver(generator)
            .RunGeneratorsAndUpdateCompilation(Compile(source), out var output, out var diagnostics);

        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var text = string.Concat(output.SyntaxTrees
            .Where(t => t.FilePath.EndsWith(fileName, StringComparison.Ordinal))
            .Select(t => t.ToString()));
        Assert.False(string.IsNullOrWhiteSpace(text), $"the generator produced no {fileName}");
        return text;
    }

    private static CSharpCompilation Compile(string source) => GeneratorCompileHarness.Compiles(
        CSharpCompilation.Create(
            "CurrentPatRestProbe",
            [CSharpSyntaxTree.ParseText(source)],
            References,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)));

    private static readonly MetadataReference[] References = EndpointRuntimeHarness.References();
}
