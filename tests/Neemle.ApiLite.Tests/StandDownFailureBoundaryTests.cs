// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-44, pass FULL, round 1.
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class StandDownFailureBoundaryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Stand_down_suppresses_failures_in_controller_reads(bool registration)
    {
        const string source = """
            using Neemle.ApiLite;

            namespace Wire;

            [ApiController("probe")]
            public sealed class ProbeController
            {
                private ProbeController() { }
            }
            """;

        var compilation = GeneratorCompileHarness.Compile(
            "StandDownFailure", source,
            GeneratorCompileHarness.ShippedReferences());

        Assert.DoesNotContain(
            compilation.GetDiagnostics(),
            d => d.Severity == DiagnosticSeverity.Error);

        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.ApiLitePreCompile"] = "true",
        });

        IIncrementalGenerator generator = registration
            ? new RegistrationGenerator()
            : new ApiGenerator();

        var run = GeneratorCompileHarness.Run(
            compilation, properties, generator);

        Assert.Empty(run.Result.Results.Single().GeneratedSources);
        Assert.True(run.Diagnostics.IsEmpty,
            string.Join("\n", run.Diagnostics.Select(d => d.ToString())));
    }
}
