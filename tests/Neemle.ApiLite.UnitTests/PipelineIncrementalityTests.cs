using System.Diagnostics;
using System.Text;
using Microsoft.CodeAnalysis;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.ApiLite.Tests;

// APIL-60 (increment 2, round C1): a read stage reads every node again whenever the compilation changes, and what it
// reads is compared with what it read before. An edit that touches no controller and no validated type must leave
// every read output Cached or Unchanged and the generated source as it was; an edit to a controller's route or to a
// validated property must show as Modified, so the first claim is not a stage that never notices anything.
[Trait("Layer", "Unit")]
public sealed class PipelineIncrementalityTests(ITestOutputHelper output)
{
    private const int OpenApi = 2;
    private const int Registration = 3;
    private const int Validation = 4;

    public static IEnumerable<object[]> Rows() =>
    [
        [OpenApi, "[Get(\"ping\")]", "[Get(\"pong\")]"],
        [Registration, "class ProbeController", "class RenamedController"],
        [Validation, "string Name", "string Title"],
    ];

    private static SyntaxTree Unrelated() =>
        GeneratorCompileHarness.Parse("namespace Other { public sealed class Unrelated { } }");

    [Theory(DisplayName = "an unrelated tree leaves the read outputs Cached or Unchanged and the generated source as it was")]
    [MemberData(nameof(Rows))]
    public void An_unrelated_edit_preserves_the_read_values(int row, string from, string to)
    {
        _ = from;
        _ = to;
        var (name, generator, step) = PipelineFixture.Pipelines[row];
        var compilation = PipelineFixture.Compile(PipelineFixture.Source, "Incrementality" + row);

        var driver = PipelineFixture.Driver(generator(), BuildProperties.None).RunGenerators(compilation);
        Assert.Null(driver.GetRunResult().Results.Single().Exception);
        var sources = PipelineFixture.Sources(driver);
        Assert.NotEmpty(sources);
        Assert.NotEmpty(PipelineFixture.Read(driver, step));

        driver = driver.RunGenerators(compilation);
        var again = PipelineFixture.Read(driver, step);
        Assert.NotEmpty(again);
        Assert.All(again, r => Assert.True(r.Reason == IncrementalStepRunReason.Cached, $"{name}: {r.Reason}"));

        driver = driver.RunGenerators(GeneratorCompileHarness.Compiles(compilation.AddSyntaxTrees(Unrelated())));
        var edited = PipelineFixture.Read(driver, step);
        Assert.NotEmpty(edited);
        Assert.All(edited, r => Assert.True(
            r.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
            $"{name} read output after an unrelated tree: {r.Reason}"));
        Assert.Equal(sources, PipelineFixture.Sources(driver));
    }

    [Theory(DisplayName = "control: an edit to the declaration the stage reads shows as a Modified read output")]
    [MemberData(nameof(Rows))]
    public void A_related_edit_modifies_the_read_value(int row, string from, string to)
    {
        var (name, generator, step) = PipelineFixture.Pipelines[row];
        var compilation = PipelineFixture.Compile(PipelineFixture.Source, "IncrementalityControl" + row);
        var driver = PipelineFixture.Driver(generator(), BuildProperties.None).RunGenerators(compilation);
        var sources = PipelineFixture.Sources(driver);

        Assert.Contains(from, PipelineFixture.Source, StringComparison.Ordinal);
        var tree = compilation.SyntaxTrees.Single();
        var changed = GeneratorCompileHarness.Compiles(compilation.ReplaceSyntaxTree(
            tree, GeneratorCompileHarness.Parse(PipelineFixture.Source.Replace(from, to, StringComparison.Ordinal))));
        driver = driver.RunGenerators(changed);

        Assert.Contains(PipelineFixture.Read(driver, step), r => r.Reason == IncrementalStepRunReason.Modified);
        Assert.NotEqual(sources, PipelineFixture.Sources(driver));
        _ = name;
    }

    [Fact(DisplayName = "two hundred controllers: an unrelated tree reads every node again, finds each unchanged, and writes nothing again")]
    public void Two_hundred_controllers_are_read_again_and_found_unchanged()
    {
        var compilation = PipelineFixture.Compile(TwoHundredControllers(), "TwoHundred");
        var driver = PipelineFixture.Driver(new Generator.ApiGenerator(), BuildProperties.None);

        var cold = Stopwatch.StartNew();
        driver = driver.RunGenerators(compilation);
        cold.Stop();
        var sources = PipelineFixture.Sources(driver);
        Assert.Equal(200, PipelineFixture.Read(driver, Generator.ApiGenerator.ReadStep).Count);

        var times = new List<long>();
        driver = EditFiveTimes(driver, compilation, times);

        var reads = PipelineFixture.Read(driver, Generator.ApiGenerator.ReadStep);
        output.WriteLine(
            $"200 controllers: cold run {cold.ElapsedMilliseconds} ms; runs after an unrelated tree "
            + $"{string.Join(", ", times)} ms; read executions in the last {reads.Count(r => r.Reason != IncrementalStepRunReason.Cached)}");
        Assert.Equal(200, reads.Count);
        Assert.All(reads, r => Assert.Equal(IncrementalStepRunReason.Unchanged, r.Reason));
        var outputs = driver.GetRunResult().Results.Single().TrackedOutputSteps.Values
            .SelectMany(s => s).SelectMany(s => s.Outputs).Select(o => o.Reason).ToArray();
        Assert.NotEmpty(outputs);
        Assert.All(outputs, r => Assert.True(
            r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, $"an output reran: {r}"));
        Assert.Equal(sources, PipelineFixture.Sources(driver));
    }

    private static string TwoHundredControllers()
    {
        var source = new StringBuilder("using Neemle.ApiLite;\nusing System.Threading.Tasks;\nnamespace Wire;\n");
        for (var i = 0; i < 200; i++)
            source.Append(
                $"[ApiController(\"c{i}\")] public sealed class C{i}Controller {{ [Get(\"ping\")] public Task Ping() => Task.CompletedTask; }}\n");
        return source.ToString();
    }

    // Five edits in a row, each one more unrelated tree: the first runs code the cold run did not reach, so the later
    // ones say what an edit costs once warm. The time is reported, not asserted.
    private static GeneratorDriver EditFiveTimes(GeneratorDriver driver, Compilation compilation, List<long> times)
    {
        var edited = compilation;
        for (var i = 0; i < 5; i++)
        {
            edited = GeneratorCompileHarness.Compiles(
                edited.AddSyntaxTrees(GeneratorCompileHarness.Parse(
                    $"namespace Other{i} {{ public sealed class Unrelated {{ }} }}")));
            var run = Stopwatch.StartNew();
            driver = driver.RunGenerators(edited);
            run.Stop();
            times.Add(run.ElapsedMilliseconds);
        }
        return driver;
    }
}
