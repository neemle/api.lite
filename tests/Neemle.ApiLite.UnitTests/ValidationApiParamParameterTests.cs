using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-122 AC 5: a constraint stated twice on an action parameter is not a body member's and is never reported.
[Trait("Layer", "Unit")]
public sealed class ValidationApiParamParameterTests
{
    // The property is the control: it makes the generator read the type, and it is the one report owed.
    private const string Source = """
        #nullable enable
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;
        namespace Probe;

        [ApiController("items")]
        public sealed class Items
        {
            [Maximum(3), ApiParam("d", Maximum = 3)] public int Stated { get; set; }

            [Get("{same}/{differs}")]
            public Task<Outcome<string>> One(
                [Maximum(3), ApiParam("d", Maximum = 3)] int same,
                [Maximum(3), ApiParam("d", Maximum = 4)] int differs) => null!;
        }
        """;

    [Fact(DisplayName = "[UC-026] a constraint stated twice on an action parameter is not reported")]
    public void An_action_parameter_is_not_reported()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("TwinParameters", Source, GeneratorCompileHarness.PlatformReferences()),
            new ValidationGenerator());

        Assert.DoesNotContain(run.Output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        var twin = Assert.Single(run.Diagnostics, d => d.Id is "APILITE047" or "APILITE048");
        Assert.Equal("APILITE048", twin.Id);
        Assert.Contains("'Probe.Items.Stated'", twin.GetMessage(), StringComparison.Ordinal);
    }
}
