using System.Reflection;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Validation;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class ValidationCheckAttributeTests
{
    private const string Source = """
        using Neemle.ApiLite.Validation;

        namespace Probe;

        public static class Rules { public static bool Ok(string? v) => true; }

        public sealed class Body
        {
            [Check(nameof(Own), ErrorMessage = "{Name} is off", Code = "own")]
            [Check(typeof(Rules), nameof(Rules.Ok))]
            public string? V { get; set; }

            public static bool Own(string? v) => true;
        }
        """;

    [Fact(DisplayName = "[UC-025] a compiled body carries both forms of the attribute, read back by reflection")]
    public void A_compiled_body_carries_both_forms()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "CheckAttribute_" + Guid.NewGuid().ToString("N"), Source, GeneratorCompileHarness.PlatformReferences());
        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
        Assert.Empty(run.Diagnostics);

        var property = GeneratorCompileHarness.EmitAndLoad(run).GetType("Probe.Body")!.GetProperty("V")!;
        var checks = property.GetCustomAttributes<CheckAttribute>().OrderBy(c => c.Code is null).ToArray();

        Assert.Equal(2, checks.Length);
        Assert.Equal(("{Name} is off", "own"), (checks[0].ErrorMessage, checks[0].Code));
        Assert.Equal((null, null), (checks[1].ErrorMessage, checks[1].Code));
    }
}
