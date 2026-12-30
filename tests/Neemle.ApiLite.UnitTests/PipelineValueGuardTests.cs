using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (increment 2, round C1): no pipeline node holds a symbol, a semantic model, a compilation or a generator
// syntax context. A value the incremental driver keeps between runs keeps whatever it references alive, so a read stage
// returns a model of strings and records, never the symbol it read it from. The six read stages are walked through the
// driver's step tracking: every value of every step reachable from an output, a syntax node or a compilation only as
// the first stage's value or the pair a later stage is handed.
[Trait("Layer", "Unit")]
public sealed class PipelineValueGuardTests
{
    public static IEnumerable<object[]> Rows() => PipelineFixture.PipelineRows();

    [Theory(DisplayName = "no value of the pipeline holds a symbol, a semantic model, a compilation or a syntax context")]
    [MemberData(nameof(Rows))]
    public void No_pipeline_value_retains_a_compilation_object(int row)
    {
        var (name, generator, step) = PipelineFixture.Pipelines[row];
        var driver = PipelineFixture.Driver(generator(), BuildProperties.None)
            .RunGenerators(PipelineFixture.Compile(PipelineFixture.Source, "PipelineValueGuard"));
        Assert.Null(driver.GetRunResult().Results.Single().Exception);

        // Not vacuous: the stage this row names read a value in this run.
        Assert.NotEmpty(PipelineFixture.Read(driver, step));

        var retained = PipelineFixture.AllSteps(driver)
            .SelectMany(s => s.Outputs.Select(o => (Step: s.Name ?? "(unnamed)", Found: PipelineFixture.Retained(o.Value))))
            .Where(x => x.Found is not null)
            .Select(x => $"{x.Step} holds a {x.Found}")
            .Distinct()
            .ToArray();
        Assert.True(retained.Length == 0, $"{name}: {string.Join("; ", retained)}");
    }

    [Theory(DisplayName = "stood down: no read stage produces a value, and no source and no diagnostic is written")]
    [MemberData(nameof(Rows))]
    public void A_stood_down_run_reads_nothing_and_writes_nothing(int row)
    {
        var (name, generator, step) = PipelineFixture.Pipelines[row];
        var compilation = PipelineFixture.Compile(PipelineFixture.Source, "PipelineStoodDown");

        // Control: the same stage does read in a run that does not stand down.
        var control = PipelineFixture.Driver(generator(), BuildProperties.None).RunGenerators(compilation);
        Assert.NotEmpty(PipelineFixture.Read(control, step));

        var driver = PipelineFixture.Driver(generator(), PipelineFixture.StoodDown).RunGenerators(compilation);
        var cold = PipelineFixture.Read(driver, step);
        driver = driver.RunGenerators(GeneratorCompileHarness.Compiles(compilation.AddSyntaxTrees(
            GeneratorCompileHarness.Parse("namespace Other { public sealed class Unrelated { } }"))));
        var edited = PipelineFixture.Read(driver, step);

        Assert.True(
            cold.Count == 0 && edited.Count == 0,
            $"{name}: the read stage ran while stood down: cold={cold.Count}, after an unrelated edit={edited.Count}");
        Assert.Empty(PipelineFixture.Sources(driver));
        Assert.Empty(driver.GetRunResult().Diagnostics);
    }

    [Fact(DisplayName = "the walker finds a symbol, a model and a compilation held in a model, and passes a node pair")]
    public void The_walker_is_not_blind()
    {
        var compilation = PipelineFixture.Compile(PipelineFixture.Source, "Walker");
        var tree = compilation.SyntaxTrees.Single();
        var symbol = compilation.GetTypeByMetadataName("Wire.Body")!;

        Assert.NotNull(PipelineFixture.Retained(new Holder(symbol)));
        Assert.NotNull(PipelineFixture.Retained(new Holder(compilation.GetSemanticModel(tree))));
        Assert.NotNull(PipelineFixture.Retained(new Holder(compilation)));
        Assert.NotNull(PipelineFixture.Retained(new Holder(tree.GetRoot())));
        Assert.Null(PipelineFixture.Retained((tree.GetRoot(), compilation)));
        Assert.Null(PipelineFixture.Retained(tree.GetRoot()));
        Assert.Null(PipelineFixture.Retained(System.Collections.Immutable.ImmutableArray.Create(tree.GetRoot())));
        Assert.NotNull(PipelineFixture.Retained(new[] { new Holder(tree.GetRoot()) }));
    }

    private sealed record Holder(object Inner);
}
