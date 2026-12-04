// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-44, pass FULL, round 2.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class StandDownFlipTests
{
    [Fact]
    public void Restored_output_matches_a_fresh_driver_after_an_edit_while_down()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Before",
            """
            using Neemle.ApiLite;
            using System.Threading.Tasks;
            namespace Wire;
            [McpEnvelope]
            public sealed record Body(
                [property: Neemle.ApiLite.Validation.Required] string Name);
            [ApiController("probe")]
            public sealed class ProbeController
            {
                [Post("")]
                public Task<Outcome<Body>> Echo(Body body) =>
                    Task.FromResult(Outcome<Body>.Ok(body));
                public void Hidden([ApiParam("unused")] string value) { }
            }
            """,
            GeneratorCompileHarness.ShippedReferences(),
            uniqueName: false);

        var driver = NewDriver().RunGenerators(compilation);
        Assert.Contains(driver.GetRunResult().Diagnostics, d => d.Id == "APILITE011");
        Assert.NotEmpty(Sources(driver));

        var edited = compilation.WithAssemblyName("After");
        driver = driver.WithUpdatedAnalyzerConfigOptions(Properties(true))
            .RunGenerators(edited);
        Assert.Empty(Sources(driver));
        Assert.Empty(driver.GetRunResult().Diagnostics);

        driver = driver.WithUpdatedAnalyzerConfigOptions(Properties(false))
            .RunGenerators(edited);
        var fresh = NewDriver().RunGenerators(edited);

        Assert.Contains(driver.GetRunResult().Diagnostics, d => d.Id == "APILITE011");
        Assert.Equal(Snapshot(fresh), Snapshot(driver));
    }

    private static BuildProperties Properties(bool down) => new(
        new Dictionary<string, string>
        {
            ["build_property.ApiLitePreCompile"] = down ? "true" : "false",
        });

    private static GeneratorDriver NewDriver() => CSharpGeneratorDriver.Create(
        new IIncrementalGenerator[]
        {
            new ApiGenerator(), new OpenApiGenerator(), new RegistrationGenerator(),
            new ValidationGenerator(), new JsonCodecGenerator(),
            new SeenMembersGenerator(), new McpToolGenerator(),
        }.Select(g => g.AsSourceGenerator()),
        optionsProvider: Properties(false));

    private static string[] Sources(GeneratorDriver driver) =>
        driver.GetRunResult().Results.SelectMany(r => r.GeneratedSources)
            .Select(s => s.HintName + "\n" + s.SourceText)
            .Order(StringComparer.Ordinal).ToArray();

    private static string[] Snapshot(GeneratorDriver driver) =>
        Sources(driver).Concat(driver.GetRunResult().Diagnostics
            .Select(d => d.ToString())).Order(StringComparer.Ordinal).ToArray();
}
