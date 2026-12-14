using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-192: the no-model form of McpToolFixture. A host that declares no model and a tool with no [McpTenancy] is in the
// Free form: no diagnostic, no admission guard in the wrapper. McpToolFixture.NoModel(source) builds that form from any
// source of McpToolFixture.Source; Source itself is unchanged (HarnessLegacyDefaultTests pins its text).
[Trait("Layer", "Unit")]
public sealed class NoModelFormTests
{
    private static (string[] Diagnostics, string Wrapper, Compilation Compilation) Generate(string source)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpNoModel", source, GeneratorCompileHarness.FrameworkReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator());
        return (
            [.. run.Diagnostics.Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal)).Select(d => d.Id)],
            run.Text("ApiLite.McpTools.g.cs"), run.Output);
    }

    [Fact(DisplayName = "the default form of the fixture names the tenancy and emits an admission guard; the no-model "
        + "form names none and emits none, with no diagnostic")]
    public void The_no_model_form_has_no_tenancy_and_no_guard()
    {
        var legacy = Generate(McpToolFixture.Source(McpToolFixture.Named()));
        var free = Generate(McpToolFixture.NoModel(McpToolFixture.Source(McpToolFixture.Named())));

        Assert.Contains("AdmitTenancy(", legacy.Wrapper, StringComparison.Ordinal);
        Assert.Empty(legacy.Diagnostics);
        Assert.Contains("ThingController", free.Wrapper, StringComparison.Ordinal);
        Assert.DoesNotContain("AdmitTenancy(", free.Wrapper, StringComparison.Ordinal);
        Assert.Empty(free.Diagnostics);
        Assert.DoesNotContain(
            "[McpTenancy(", McpToolFixture.NoModel(McpToolFixture.Source(McpToolFixture.Named())),
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the no-model form removes the one line of the template and nothing else of a source")]
    public void The_no_model_form_changes_one_line()
    {
        var source = McpToolFixture.Source(McpToolFixture.Named());

        var free = McpToolFixture.NoModel(source);

        Assert.Equal(source.Split('\n').Length - 1, free.Split('\n').Length);
        Assert.Equal(
            source.Split('\n').Where(l => !l.Contains("[McpTenancy(McpTenancyClass.TenantFree", StringComparison.Ordinal)),
            free.Split('\n'));
    }

    [Fact(DisplayName = "declarations land after the using lines and before every type: an assembly attribute of the "
        + "text is on the compiled assembly")]
    public void Declarations_are_inserted_before_the_types()
    {
        const string attribute = "[assembly: System.Reflection.AssemblyMetadata(\"apil192\", \"declared\")]\n";

        var (diagnostics, _, compilation) = Generate(
            McpToolFixture.NoModel(McpToolFixture.Source(McpToolFixture.Named()), attribute));

        Assert.Empty(diagnostics);
        var metadata = compilation.Assembly.GetAttributes()
            .Single(a => a.AttributeClass?.Name == "AssemblyMetadataAttribute");
        Assert.Equal("apil192", metadata.ConstructorArguments[0].Value);
        Assert.Equal("declared", metadata.ConstructorArguments[1].Value);
    }
}
