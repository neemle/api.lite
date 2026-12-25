using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNumericEqualityTests
{
    [Fact]
    public void Numerically_equal_large_bounds_are_reported_as_equal()
    {
        const string source = """
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;

            namespace Probe;

            public sealed record Body(
                [property: Minimum(1000000000000000128L),
                 ApiParam("d", Minimum = 1000000000000000128.0)]
                long Value);
            """;

        var compilation = GeneratorCompileHarness.Compile(
            "NumericEquality",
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
