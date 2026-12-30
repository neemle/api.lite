using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ClearableArgumentProseTests
{

    [Theory(DisplayName = "an MCP argument the wrapper binds as ONE value may be described, whatever CLR shape carries it")]
    [InlineData("Neemle.ApiLite.Clearable<System.Guid> reviewerUserId")]
    [InlineData("Neemle.ApiLite.Clearable<int> estimate")]
    [InlineData("System.Collections.Generic.IReadOnlyList<System.Guid>? mentions")]
    [InlineData("System.DateTime? startedAt")]
    public void A_single_valued_mcp_argument_may_carry_prose(string parameter)
    {
        var diagnostics = Diagnose(Probe(
            $$"""Update([ApiParam("what this argument means, in enough words to be documentation")] {{parameter}})"""));

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact(DisplayName = "a real body SHAPE on an MCP-only action is still APILITE011 — it is bound member by member")]
    public void A_positional_body_shape_is_still_inert()
    {
        var reported = Assert.Single(
            Diagnose(Probe(
                """Update([ApiParam("the body, described where no argument is")] ClearableProbe.Payload dto)""",
                "public sealed record Payload(string Name, int Size);")),
            d => d.Id == "APILITE011");

        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.Contains("binds member by member", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a CHECKED constraint on one of these is still refused — the change is the classification, not the checks")]
    public void A_checked_constraint_on_a_clearable_is_still_refused()
    {
        var reported = Assert.Single(
            Diagnose(Probe(
                """Update([ApiParam("which reviewer", MinLength = 36)] Neemle.ApiLite.Clearable<System.Guid> reviewerUserId)""")),
            d => d.Id == "APILITE012");

        Assert.Contains("verified by nothing", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the reclassification is scoped to MCP-only actions — a published route still describes a body on its DTO")]
    public void A_published_route_still_refuses_a_body_declaration()
    {
        var reported = Assert.Single(
            Diagnose(Probe(
                """Update([ApiParam("which reviewer, described on the parameter")] Neemle.ApiLite.Clearable<System.Guid> reviewerUserId)""",
                extra: "",
                actionAttributes: """[Post("things")]""")),
            d => d.Id == "APILITE011");

        Assert.Contains("REQUEST BODY", reported.GetMessage(), StringComparison.Ordinal);
    }

    private static Diagnostic[] Diagnose(string source)
    {
        GeneratorCompileHarness.NewDriver(new ApiGenerator())
            .RunGeneratorsAndUpdateCompilation(Compile(source), out _, out var diagnostics);
        return [.. diagnostics];
    }

    private static string Probe(
        string signature, string extra = "", string actionAttributes = """[McpTool("thing.update")]""") => $$"""
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace ClearableProbe;

        {{extra}}

        [ApiController(Versioned = true)]
        public class ProbeController
        {
            {{actionAttributes}}
            public System.Threading.Tasks.Task<IResult> {{signature}} =>
                System.Threading.Tasks.Task.FromResult(Results.Ok());
        }
        """;

    private static CSharpCompilation Compile(string source) => GeneratorCompileHarness.Compiles(
        CSharpCompilation.Create(
            "ClearableProseProbe",
            [CSharpSyntaxTree.ParseText(source)],
            References,
            new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)));

    private static readonly MetadataReference[] References = AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
        .Select(a => (MetadataReference)TestMetadataCache.FromFile(a.Location))
        .ToArray();
}
