using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (increment 2, round E2): while the generators stand down (ApiLitePreCompile=true) the six reads of the
// compilation (the JSON context, the assembly token, the tenant-free permissions, the OpenAPI prose, the registration
// identity) do not run: each step yields its standing-down value, and the generator writes no source and reports no
// diagnostic. Each step carries a tracking name, so the test reads its outputs; the control row of the same step shows,
// without the stand-down, a value that is not the standing-down one, so the stood-down row cannot pass on an empty step.
[Trait("Layer", "Unit")]
public sealed class StandDownCompilationReadTests
{
    private const string Fixture = """
        using Neemle.ApiLite;
        using System.Threading.Tasks;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "audit.read")]

        namespace Wire;

        public abstract class WireContext : System.Text.Json.Serialization.JsonSerializerContext
        {
            protected WireContext() : base(null) { }
        }

        [ApiController("probe")]
        public sealed class ProbeController
        {
            [Get("ping")]
            public Task Ping() => Task.CompletedTask;
        }
        """;

    // The step, the generator that holds it and what its value is while the generators stand down.
    private static readonly (string Name, Func<IIncrementalGenerator> Generator, string Step, Func<object?, bool> Sentinel)[]
        Steps =
        [
            ("Api jsonContext", () => new ApiGenerator(), ApiPipeline.JsonContextStep, v => v is null),
            ("Api asmToken", () => new ApiGenerator(), ApiPipeline.AsmTokenStep, v => v is string { Length: 0 }),
            ("Api tenantFree", () => new ApiGenerator(), ApiPipeline.ModelFreeStep,
                v => v is ImmutableArray<string> { IsEmpty: true }),
            ("OpenApi asmToken", () => new OpenApiGenerator(), OpenApiGenerator.AsmTokenStep,
                v => v is string { Length: 0 }),
            ("OpenApi prose", () => new OpenApiGenerator(), OpenApiGenerator.ProseStep, v => v is string { Length: 0 }),
            ("Registration identity", () => new RegistrationGenerator(), RegistrationGenerator.IdentityStep,
                v => v is ValueTuple<string, string> { Item1.Length: 0, Item2.Length: 0 }),
        ];

    public static IEnumerable<object[]> Rows() => Steps.Select((_, i) => new object[] { i });

    private static Microsoft.CodeAnalysis.CSharp.CSharpCompilation Compilation() =>
        PipelineFixture.Compile(Fixture, "StandDownCompilationRead");

    private static List<object?> Outputs(GeneratorDriver driver, string step)
    {
        var results = driver.GetRunResult().Results.Single();
        return results.TrackedSteps.TryGetValue(step, out var runs)
            ? [.. runs.SelectMany(r => r.Outputs).Select(o => o.Value)]
            : [];
    }

    [Theory(DisplayName = "control: without a stand-down the step reads a real value, not the standing-down one")]
    [MemberData(nameof(Rows))]
    public void Without_a_stand_down_the_step_reads(int row)
    {
        var (name, generator, step, sentinel) = Steps[row];
        var driver = PipelineFixture.Driver(generator(), BuildProperties.None).RunGenerators(Compilation());

        Assert.Contains(step, driver.GetRunResult().Results.Single().TrackedSteps.Keys);
        var outputs = Outputs(driver, step);
        Assert.NotEmpty(outputs);
        Assert.All(outputs, v => Assert.False(sentinel(v), $"{name} read the standing-down value without a stand-down"));
    }

    [Theory(DisplayName = "stood down: the step yields its standing-down value, cold and after an unrelated edit, and nothing is written")]
    [MemberData(nameof(Rows))]
    public void A_stood_down_run_does_not_read(int row)
    {
        var (name, generator, step, sentinel) = Steps[row];
        var compilation = Compilation();

        var driver = PipelineFixture.Driver(generator(), PipelineFixture.StoodDown).RunGenerators(compilation);
        var cold = Outputs(driver, step);
        driver = driver.RunGenerators(GeneratorCompileHarness.Compiles(compilation.AddSyntaxTrees(
            GeneratorCompileHarness.Parse("namespace Other { public sealed class Unrelated { } }"))));
        var edited = Outputs(driver, step);

        Assert.NotEmpty(cold);
        Assert.NotEmpty(edited);
        Assert.True(cold.All(sentinel) && edited.All(sentinel), $"{name} read the compilation while stood down");
        Assert.Empty(PipelineFixture.Sources(driver));
        Assert.Empty(driver.GetRunResult().Diagnostics);
    }
}
