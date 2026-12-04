using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (increment 2, TL ruling B): while the generators stand down (ApiLitePreCompile=true) the READ stage of
// ValidationGenerator, the stage that turns a declared type into a validation model, does not run. The stage carries
// the tracking name ValidationGenerator.ReadStep, so the test reads its outputs: a control run (no stand-down) shows
// the stage does read a type that has a rule, so the stood-down runs cannot pass on an empty stage.
[Trait("Layer", "Unit")]
public sealed class StandDownValidationReadTests
{
    private static CSharpCompilation Payload() =>
        GeneratorCompileHarness.Compile(
            "StandDownValidationRead",
            """
            namespace Wire;
            public sealed record Payload([property: Neemle.ApiLite.Validation.Required] string Name);
            """,
            GeneratorCompileHarness.ShippedReferences());

    private static GeneratorDriver Driver(BuildProperties properties) =>
        CSharpGeneratorDriver.Create(
            new[] { new ValidationGenerator().AsSourceGenerator() },
            optionsProvider: properties,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, true));

    // The non-null models the read step produced in the last run. A stage that did not run may leave no entry for its
    // step, which is no model; the control run asserts the entry exists (so the name is not misspelt or removed).
    private static object[] Read(GeneratorDriver driver) =>
        driver.GetRunResult().Results.Single().TrackedSteps.TryGetValue(ValidationGenerator.ReadStep, out var steps)
            ? [.. steps.SelectMany(s => s.Outputs).Select(o => o.Value).OfType<object>()]
            : [];

    [Fact(DisplayName = "control: without a stand-down the read step produces a model for the type that has a rule")]
    public void Without_a_stand_down_the_read_step_reads_the_type()
    {
        var driver = Driver(BuildProperties.None).RunGenerators(Payload());

        Assert.Contains(ValidationGenerator.ReadStep, driver.GetRunResult().Results.Single().TrackedSteps.Keys);
        Assert.NotEmpty(Read(driver));
        Assert.Contains("ApiLite.Validators.g.cs",
            driver.GetRunResult().Results.Single().GeneratedSources.Select(s => s.HintName));
    }

    [Fact(DisplayName = "stood down: the read step produces nothing, cold and after an unrelated edit, no validators")]
    public void A_stood_down_run_does_not_read()
    {
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.ApiLitePreCompile"] = "true",
        });
        var compilation = Payload();

        var driver = Driver(properties).RunGenerators(compilation);
        var cold = Read(driver);
        var coldSources = driver.GetRunResult().Results.Single().GeneratedSources;

        driver = driver.RunGenerators(compilation.AddSyntaxTrees(
            GeneratorCompileHarness.Parse("namespace Other { public sealed class Unrelated { } }")));
        var edited = Read(driver);

        Assert.True(
            cold.Length == 0 && edited.Length == 0,
            $"the validation read ran while stood down: cold={cold.Length}, after an unrelated edit={edited.Length}");
        Assert.Empty(coldSources);
        Assert.Empty(driver.GetRunResult().Results.Single().GeneratedSources);
    }
}
