// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-44, pass FULL, round 2.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ControllerReadIncrementalityTests
{
    [Fact]
    public void An_unrelated_edit_preserves_controller_read_values()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Incrementality",
            """
            using Neemle.ApiLite;
            namespace Wire;
            [ApiController("probe")]
            public sealed class ProbeController
            {
                [Get("ping")]
                public System.Threading.Tasks.Task Ping() =>
                    System.Threading.Tasks.Task.CompletedTask;
            }
            """,
            GeneratorCompileHarness.ShippedReferences());

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new[] { new ApiGenerator().AsSourceGenerator() },
            optionsProvider: BuildProperties.None,
            driverOptions: new GeneratorDriverOptions(
                IncrementalGeneratorOutputKind.None, true));

        driver = driver.RunGenerators(compilation);
        Assert.Null(driver.GetRunResult().Results.Single().Exception);
        Assert.NotEmpty(driver.GetRunResult().Results.Single().GeneratedSources);

        driver = driver.RunGenerators(compilation);
        Assert.All(Reasons(driver),
            r => Assert.Equal(IncrementalStepRunReason.Cached, r));

        driver = driver.RunGenerators(compilation.AddSyntaxTrees(
            GeneratorCompileHarness.Parse(
                "namespace Other { public sealed class Unrelated { } }")));

        Assert.All(Reasons(driver), r => Assert.True(
            r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
            $"Controller read output: {r}"));
    }

    private static IncrementalStepRunReason[] Reasons(GeneratorDriver driver)
    {
        var pending = new Stack<IncrementalGeneratorRunStep>(
            driver.GetRunResult().Results.Single().TrackedOutputSteps.Values
                .SelectMany(s => s));
        var seen = new HashSet<IncrementalGeneratorRunStep>();
        var reasons = new List<IncrementalStepRunReason>();
        while (pending.TryPop(out var step))
        {
            if (!seen.Add(step)) continue;
            reasons.AddRange(step.Outputs
                .Where(o => o.Value is ApiGenerator.ControllerRead)
                .Select(o => o.Reason));
            foreach (var input in step.Inputs) pending.Push(input.Source);
        }
        Assert.NotEmpty(reasons);
        return reasons.ToArray();
    }
}
