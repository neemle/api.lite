// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-44, pass FULL, round 2.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ConstantContextRetentionTests
{
    [Fact]
    public void Constant_pipeline_caches_results_without_semantic_contexts()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ConstantRetention",
            """
            namespace Wire;
            public sealed class Payload
            {
                [Neemle.ApiLite.McpSchemaConst("schema")]
                public string Kind => "wire";
            }
            """,
            GeneratorCompileHarness.ShippedReferences());

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new[] { new McpToolGenerator().AsSourceGenerator() },
            optionsProvider: BuildProperties.None,
            driverOptions: new GeneratorDriverOptions(
                IncrementalGeneratorOutputKind.None, true));
        driver = driver.RunGenerators(compilation);

        var result = driver.GetRunResult().Results.Single();
        Assert.Null(result.Exception);
        Assert.Contains(result.Diagnostics, d => d.Id == "APILITE013");

        var pending = new Stack<IncrementalGeneratorRunStep>(
            result.TrackedOutputSteps.Values.SelectMany(s => s));
        var seen = new HashSet<IncrementalGeneratorRunStep>();
        var models = new HashSet<SemanticModel>();
        while (pending.TryPop(out var step))
        {
            if (!seen.Add(step)) continue;
            foreach (var output in step.Outputs)
                if (output.Value is GeneratorAttributeSyntaxContext context)
                    models.Add(context.SemanticModel);
            foreach (var input in step.Inputs) pending.Push(input.Source);
        }

        var retainedModels = models.Count;
        Assert.Equal(0, retainedModels);
    }
}
