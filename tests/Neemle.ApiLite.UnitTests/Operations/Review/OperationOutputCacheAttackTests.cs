// Reviewer-authored test, admitted unchanged. Provenance: item APIL-217, pass FULL, round 2.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class OperationOutputCacheAttackTests
{
    [Fact]
    public void An_unrelated_edit_keeps_controller_outputs_cached()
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

        driver = driver.RunGenerators(compilation.AddSyntaxTrees(
            GeneratorCompileHarness.Parse(
                "namespace Other { public sealed class Unrelated { } }")));

        var result = driver.GetRunResult().Results.Single();
        Assert.Null(result.Exception);

        var outputReasons = result.TrackedOutputSteps.Values
            .SelectMany(steps => steps)
            .SelectMany(step => step.Outputs)
            .Select(output => output.Reason)
            .ToArray();

        Assert.NotEmpty(outputReasons);
        Assert.All(outputReasons,
            reason => Assert.Equal(IncrementalStepRunReason.Cached, reason));
    }
}
