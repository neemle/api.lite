using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-153: a compiled Collect walking a nested list, writing the paths through the Runtime's sink.
[Trait("Layer", "Integration")]
public sealed class ValidationCollectNestedRuntimeTests
{
    private const string Source = """
        using System.Collections.Generic;
        using Neemle.ApiLite.Validation;
        namespace Walk;

        public sealed class Entry
        {
            [Required] public string? Name { get; set; }
        }

        public sealed class Holder
        {
            [Valid] public List<Entry>? Entries { get; set; } = new() { new Entry(), null! };
        }
        """;

    [Fact(DisplayName = "[UC-027] a compiled Collect names each element by its index")]
    public void A_compiled_Collect_walks_a_list()
    {
        var assembly = GeneratorCompileHarness.EmitAndLoad(GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Walk", Source, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteValidationErrors"] = "list",
            }),
            new ValidationGenerator()));
        var holder = assembly.GetType("Walk.Holder")!;
        var sink = new ValidationErrorSink();

        assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!
            .GetMethod("Collect", BindingFlags.Static | BindingFlags.NonPublic, [holder, typeof(ValidationErrorSink)])!
            .Invoke(null, [Activator.CreateInstance(holder), sink]);

        Assert.Equal(
            new[] { "entries[0].name", "entries[1]" }, sink.Errors.Select(e => e.Field).ToArray());
    }
}
