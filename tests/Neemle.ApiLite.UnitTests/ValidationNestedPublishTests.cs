using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedPublishTests
{
    private const string Source = """
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxNested;

        public sealed class Address { [Required] public string? City { get; set; } }

        public sealed class Body
        {
            {ATTRIBUTE}
            public Address? Home { get; set; }
            [Required] public string? Name { get; set; }
        }

        [ApiController("probe")]
        public class ProbeController
        {
            [Post("")]
            public Task<IResult> Save(Body body) => Task.FromResult(Results.Ok());
        }
        """;

    private static string OpenApi(string attribute)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "FxNested", Source.Replace("{ATTRIBUTE}", attribute, Ordinal),
            GeneratorCompileHarness.PlatformReferences(), uniqueName: false);
        var run = GeneratorCompileHarness.Run(compilation, new OpenApiGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return run.Text("ApiLite.OpenApi.g.cs");
    }

    [Fact(DisplayName = "[UC-026] a [Valid] on a body member leaves the published OpenAPI document byte-identical")]
    public void A_valid_leaves_the_openapi_document_unchanged()
    {
        var without = OpenApi("");

        Assert.Contains("probe", without, Ordinal);
        Assert.Equal(without, OpenApi("[Valid]"));
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a [Valid] on an action parameter, where nothing reads it, is reported")]
    public void A_valid_on_an_action_parameter_is_reported()
    {
        var source = Source.Replace("{ATTRIBUTE}", "", Ordinal)
            .Replace("Save(Body body)", "Save([Valid] Address q, Body body)", Ordinal);
        var compilation = GeneratorCompileHarness.Compile(
            "FxNestedParam", source, GeneratorCompileHarness.PlatformReferences());

        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator());

        Assert.Contains(run.Diagnostics, d => d.Id == "APILITE006");
    }

    private static readonly string[] OneTypeFiles =
    [
        "src/Neemle.ApiLite.Runtime/ValidAttribute.cs", "src/Neemle.ApiLite.Generator/ValidTargets.cs",
        "src/Neemle.ApiLite.Generator/ValidEmit.cs",
    ];

    private static string Read(string path) => File.ReadAllText(LibraryTree.Path(path.Split('/')));

    [Fact(DisplayName = "[UC-025] the files of the cascade keep 120 columns and one type per file")]
    public void The_files_keep_the_maintainability_limits()
    {
        Assert.All(OneTypeFiles, path => Assert.Equal(
            1, Read(path).Split('\n').Count(line => line.StartsWith("internal ", Ordinal)
                || line.StartsWith("public ", Ordinal))));
        Assert.All(OneTypeFiles, path => Assert.All(
            Read(path).Split('\n'), line => Assert.True(line.Length <= 120, path + ": " + line)));
    }

    [Fact(DisplayName = "[UC-025] the docs state what the cascade does and what it leaves out")]
    public void The_docs_state_what_exists()
    {
        var doc = Read("docs/diagnostics.md");
        var section = doc[doc.IndexOf("## APILITE042", Ordinal)..doc.IndexOf("## APILITE049", Ordinal)];

        Assert.Contains("`[Valid]` is checked this way too", section, Ordinal);
        Assert.Contains("a class of a referenced assembly", section, Ordinal);
        Assert.Contains("is a build error, `APILITE045`, at every `[Valid]` member on the cycle", section, Ordinal);
        Assert.Contains("skips a null nested object and does not refuse it: check it in the action", section, Ordinal);
        Assert.Contains("extra rules of a derived instance are not run", section, Ordinal);
        Assert.Contains("constructor-bound member is `APILITE007` and a member the tool does not", section, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] the attribute remarks state what the cascade does and what it leaves out")]
    public void The_attribute_states_what_exists()
    {
        var attribute = Read("src/Neemle.ApiLite.Runtime/ValidAttribute.cs");

        Assert.Contains("(A to B and back to A, or A to A) is a build error, APILITE045", attribute, Ordinal);
        Assert.Contains("a null nested object is skipped", attribute, Ordinal);
        Assert.Contains("or an <c>Optional&lt;T&gt;</c> of such a class", attribute, Ordinal);
        Assert.Contains("a <c>Clearable&lt;T&gt;</c> included, is reported as APILITE042", attribute, Ordinal);
        Assert.Contains("no message and no code of its own", attribute, Ordinal);
        Assert.Contains("does not refuse it, so check it in the action", attribute, Ordinal);
        Assert.Contains("extra rules of a derived instance are not run", attribute, Ordinal);
        Assert.Contains("constructor-bound one is APILITE007 and a member the tool does not bind", attribute, Ordinal);
    }
}
