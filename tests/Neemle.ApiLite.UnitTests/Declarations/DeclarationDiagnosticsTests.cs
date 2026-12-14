using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DeclarationDiagnosticsTests
{
    private const string Duplicated = """
        [assembly: ApiLiteModel("orgId", typeof(Guid), typeof(HostAccess))]
        [assembly: ApiLiteModel("orgId", typeof(Guid), typeof(HostAccess))]
        """;

    private static IEnumerable<string> Rows() =>
        File.ReadAllLines(LibraryTree.Path("src", "Neemle.ApiLite.Generator", "AnalyzerReleases.Unshipped.md"))
            .Where(l => l.StartsWith("APILITE0", StringComparison.Ordinal));

    private static GeneratorDriver Run(string declarations, BuildProperties properties) =>
        PipelineFixture.Driver(new DeclarationProbeGenerator(), properties)
            .RunGenerators(DeclarationFixture.Compile(declarations));

    [Fact(DisplayName = "every declaration diagnostic is an error with one row in AnalyzerReleases.Unshipped.md")]
    public void Every_diagnostic_has_one_release_row()
    {
        var rows = Rows().ToList();
        var ids = DeclarationDiagnostics.All.Select(d => d.Id).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(
            ["APILITE054", "APILITE055", "APILITE056", "APILITE057", "APILITE058", "APILITE059", "APILITE060",
                "APILITE061"], ids);
        Assert.All(DeclarationDiagnostics.All, d =>
        {
            Assert.Equal(DiagnosticSeverity.Error, d.DefaultSeverity);
            Assert.Equal("ApiLite", d.Category);
            Assert.Single(rows, r => r.StartsWith(d.Id + " | ApiLite | Error | ", StringComparison.Ordinal));
        });
    }

    [Fact(DisplayName = "a declaration problem reaches the build as an error at the attribute that repeats it")]
    public void A_problem_reaches_the_build()
    {
        var driver = Run(Duplicated, BuildProperties.None);

        var diagnostic = Assert.Single(driver.GetRunResult().Diagnostics);
        var span = diagnostic.Location.GetLineSpan();
        Assert.Equal("APILITE054", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("Declarations0.cs", span.Path);
        Assert.Equal(5, span.StartLinePosition.Line);
        Assert.Contains("The model 'orgId' is declared more than once", diagnostic.GetMessage());
    }

    [Fact(DisplayName = "a host that declares nothing wrong gets no diagnostic")]
    public void A_host_that_declares_nothing_wrong_gets_none()
    {
        var driver = Run(DeclarationFixture.Everything, BuildProperties.None);

        Assert.Empty(driver.GetRunResult().Diagnostics);
    }

    [Fact(DisplayName = "while the generators stand down no declaration is read and no diagnostic is reported")]
    public void Standing_down_reads_and_reports_nothing()
    {
        var driver = Run(Duplicated, PipelineFixture.StoodDown);

        Assert.Empty(driver.GetRunResult().Diagnostics);
        var read = Assert.Single(PipelineFixture.Read(driver, DeclarationProvider.Step));
        Assert.Equal(ModelDeclarations.Empty, read.Value);
    }
}
