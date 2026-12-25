using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-126: a compiled Collect writing into the Runtime's sink.
[Trait("Layer", "Integration")]
public sealed class ValidationCollectRuntimeTests
{
    private const string Source = """
        using Neemle.ApiLite.Validation;
        namespace Collecting;

        public sealed class Pair
        {
            [Required] public string? First { get; set; }
            [Required] public string? Second { get; set; }
        }
        """;

    [Fact(DisplayName = "[UC-027] a compiled Collect stores both errors of a body and stops at the cap")]
    public void A_compiled_Collect_fills_the_sink()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Collecting", Source, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteValidationErrors"] = "list",
            }),
            new ValidationGenerator());
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        var declared = assembly.GetType("Collecting.Pair")!;
        var collect = assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!.GetMethod(
            "Collect", BindingFlags.Static | BindingFlags.NonPublic, [declared, typeof(ValidationErrorSink)])!;
        var sink = new ValidationErrorSink();

        collect.Invoke(null, [Activator.CreateInstance(declared), sink]);

        Assert.Equal(new[] { "first", "second" }, sink.Errors.Select(e => e.Field).ToArray());
        for (var i = sink.Count; i < ValidationErrorSink.Cap; i++) sink.Add("f", "c", "m");
        collect.Invoke(null, [Activator.CreateInstance(declared), sink]);
        Assert.Equal((ValidationErrorSink.Cap, true), (sink.Count, sink.Truncated));
    }
}
