// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-44, pass FULL, round 1.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class StandDownReadWorkTests
{
    [Fact]
    public void Stand_down_does_not_render_a_manifest_to_discard()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "DiscardedManifest",
            """
            namespace Wire;
            [Neemle.ApiLite.McpEnvelope]
            public sealed record Payload(string Name);
            """,
            GeneratorCompileHarness.ShippedReferences());

        var control = GeneratorCompileHarness.Run(
            compilation, new SeenMembersGenerator());
        Assert.Single(control.Result.Results.Single().GeneratedSources);

        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.ApiLitePreCompile"] = "true",
        });

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new[] { new SeenMembersGenerator().AsSourceGenerator() },
            optionsProvider: properties,
            driverOptions: new GeneratorDriverOptions(
                IncrementalGeneratorOutputKind.None, true));

        driver = driver.RunGenerators(compilation);
        var cold = Rendered(driver);

        driver = driver.RunGenerators(compilation.AddSyntaxTrees(
            GeneratorCompileHarness.Parse(
                "namespace Other { public sealed class Unrelated { } }")));
        var edited = Rendered(driver);

        Assert.True(cold.Length == 0 && edited.Length == 0,
            $"Manifest strings rendered while stood down: " +
            $"cold={cold.Length}, unrelated edit={edited.Length}");

        static string[] Rendered(GeneratorDriver driver)
        {
            var result = driver.GetRunResult().Results.Single();
            return result.TrackedSteps.TryGetValue(
                SeenMembersGenerator.ManifestStep, out var steps)
                ? steps.SelectMany(s => s.Outputs)
                    .Select(o => o.Value)
                    .OfType<string>()
                    .Where(s => s.Length > 0)
                    .ToArray()
                : [];
        }
    }
}
