using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallGateFileTests
{
    private static CSharpCompilation Compiled() => GeneratorCompileHarness.Compile(
        "GatedCalls" + Guid.NewGuid().ToString("N"),
        [GeneratorCompileHarness.Parse(ProtocolFixture.Markers, path: "Markers.cs"),
            GeneratorCompileHarness.Parse(OperationCallGateHost.Source, path: "Shop.cs")],
        GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                .Select(file => Path.Combine(AppContext.BaseDirectory, file))));

    [Theory(DisplayName = "[APIL-238] a call with its checks has no reflection and compiles with warnings as errors")]
    [InlineData("none")]
    [InlineData(OperationCallGateRun.Enter)]
    public void A_gated_call_compiles_clean(string actor)
    {
        var run = GeneratorCompileHarness.Run(
            Compiled(), OperationCallFixture.Properties(actor, "none"), OperationCallFixture.Application()
                .Where(x => x is not McpToolGenerator).ToArray());

        var calls = run.Output.SyntaxTrees
            .Where(t => Path.GetFileName(t.FilePath).StartsWith(OperationCallFixture.Prefix, StringComparison.Ordinal))
            .ToList();
        Assert.Equal(12, calls.Count);
        var options = ((CSharpCompilation)run.Output).Options.WithGeneralDiagnosticOption(ReportDiagnostic.Error);
        Assert.Empty(((CSharpCompilation)run.Output).WithOptions(options).GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && calls.Contains(d.Location.SourceTree!)));
        foreach (var text in calls.Select(c => c.ToString()))
        foreach (var banned in new[] { "Reflection", "MakeGeneric", "Activator", "typeof(", ".GetType(" })
            Assert.DoesNotContain(banned, text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-238] an unrelated edit leaves every read of a checked action cached, and a read keeps "
        + "no symbol")]
    public void An_unrelated_edit_keeps_the_reads()
    {
        var compilation = Compiled();
        var driver = PipelineFixture.Driver(new ProtocolGenerator(), BuildProperties.None).RunGenerators(compilation);

        driver = driver.RunGenerators(compilation.AddSyntaxTrees(
            GeneratorCompileHarness.Parse("namespace Other { public sealed class Unrelated { } }")));

        var read = PipelineFixture.Read(driver, ProtocolGenerator.ReadStep);
        Assert.Equal(12, read.Count);
        Assert.All(read, r => Assert.True(
            r.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, $"{r.Reason}"));
        Assert.All(read, r => Assert.Null(PipelineFixture.Retained(r.Value)));
    }
}
