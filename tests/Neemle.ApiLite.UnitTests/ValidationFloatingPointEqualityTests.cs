using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationFloatingPointEqualityTests
{
    [Fact]
    public void Identical_whole_valued_double_bounds_are_equal()
    {
        const string source = """
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;

            namespace Probe;

            public sealed record Body(
                [property: Minimum(36028797018963968.0),
                 ApiParam("d", Minimum = 36028797018963968.0)]
                double Value);
            """;

        var compilation = GeneratorCompileHarness.Compile(
            "FloatingPointEquality",
            source,
            GeneratorCompileHarness.PlatformReferences());

        var run = GeneratorCompileHarness.Run(
            compilation,
            new ValidationGenerator());

        var diagnostics = run.Diagnostics
            .Where(d => d.Id is "APILITE047" or "APILITE048")
            .ToArray();

        var diagnostic = Assert.Single(diagnostics);

        Assert.Equal("APILITE048", diagnostic.Id);
        Assert.Equal(
            DiagnosticSeverity.Warning,
            diagnostic.Severity);
    }
}
