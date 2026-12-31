using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ProtocolFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtocolIncrementalityTests
{
    private static readonly string Source = Orders("""
        [Grpc] [Get("one")] public Task Read() => Task.CompletedTask;
        [Soap] [Post("")] public Task Add() => Task.CompletedTask;
        [Grpc] public Task Reset() => Task.CompletedTask;
        """);

    private static GeneratorDriver Driver(CSharpCompilation compilation, BuildProperties properties) =>
        PipelineFixture.Driver(new ProtocolGenerator(), properties).RunGenerators(compilation);

    private static CSharpCompilation Edited(CSharpCompilation compilation, string from, string to)
    {
        var tree = compilation.SyntaxTrees.Single(t => t.FilePath == "Shop.cs");
        Assert.Contains(from, Source, StringComparison.Ordinal);
        return GeneratorCompileHarness.Compiles(compilation.ReplaceSyntaxTree(
            tree, GeneratorCompileHarness.Parse(Source.Replace(from, to, StringComparison.Ordinal), path: "Shop.cs")));
    }

    [Fact(DisplayName = "[APIL-236 AC6] an unrelated edit leaves every read of a marked action cached")]
    public void An_unrelated_edit_keeps_the_read()
    {
        var compilation = Compile(Source);
        var driver = Driver(compilation, BuildProperties.None);
        Assert.Equal(3, PipelineFixture.Read(driver, ProtocolGenerator.ReadStep).Count);

        driver = driver.RunGenerators(GeneratorCompileHarness.Compiles(compilation.AddSyntaxTrees(
            GeneratorCompileHarness.Parse("namespace Other { public sealed class Unrelated { } }"))));

        var read = PipelineFixture.Read(driver, ProtocolGenerator.ReadStep);
        Assert.Equal(3, read.Count);
        Assert.All(read, r => Assert.True(
            r.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, $"{r.Reason}"));
        Assert.All(read, r => Assert.Null(PipelineFixture.Retained(r.Value)));
        Assert.Single(driver.GetRunResult().Diagnostics);
    }

    [Fact(DisplayName = "[APIL-236 AC6] an edit above the marked actions of a file leaves the reads of the carried "
        + "ones unchanged, and moves the report of the refused one")]
    public void A_moved_carried_action_is_unchanged()
    {
        var compilation = Compile(Source);
        var driver = Driver(compilation, BuildProperties.None);

        driver = driver.RunGenerators(Edited(compilation, "namespace Shop", "// a line above\nnamespace Shop"));

        var read = PipelineFixture.Read(driver, ProtocolGenerator.ReadStep);
        Assert.Equal(3, read.Count);
        Assert.Single(read, r => r.Reason == IncrementalStepRunReason.Modified);
        Assert.Equal(2, read.Count(r => r.Reason == IncrementalStepRunReason.Unchanged));
    }

    [Fact(DisplayName = "[APIL-236 AC6] control: giving a refused action its verb changes its read alone")]
    public void A_changed_action_is_read_anew()
    {
        var compilation = Compile(Source);
        var driver = Driver(compilation, BuildProperties.None);

        driver = driver.RunGenerators(
            Edited(compilation, "[Grpc] public Task Reset", "[Grpc] [Get(\"x\")] public Task Reset"));

        Assert.Single(
            PipelineFixture.Read(driver, ProtocolGenerator.ReadStep),
            r => r.Reason == IncrementalStepRunReason.Modified);
        Assert.Empty(driver.GetRunResult().Diagnostics);
    }

    [Fact(DisplayName = "[APIL-236] under ApiLitePreCompile=true nothing is read or reported")]
    public void Stood_down_it_reads_nothing()
    {
        var driver = Driver(Compile(Source), PipelineFixture.StoodDown);

        Assert.Empty(PipelineFixture.Read(driver, ProtocolGenerator.ReadStep));
        Assert.Empty(driver.GetRunResult().Diagnostics);
        Assert.Empty(driver.GetRunResult().GeneratedTrees);
    }
}
