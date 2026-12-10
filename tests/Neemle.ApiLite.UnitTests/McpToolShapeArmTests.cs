using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpToolFixture;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the member and parameter shapes of an [McpTool] that McpToolShapeTests does not
// reach: a member that is a clearable, a set of something no reader exists for, a configured map that opts in to
// array or object values, a set of records whose own member cannot be read, an alias sentence on a member of a body
// shape, a parameter that is an array, a Structured that returns an interface. Refusal rows name the sentence of
// the refusal, emission rows read the generated wrapper, as the other McpTool fixtures do.
[Trait("Layer", "Unit")]
public sealed class McpToolShapeArmTests
{
    private const string Stubs = """
        public readonly struct Clearable<T> { }
        public readonly struct StrictNumeric<T> { }
        [AttributeUsage(AttributeTargets.Property)]
        public sealed class McpConfiguredMapAttribute : Attribute
        {
            public bool AllowsStringArrayValues { get; set; }
            public bool AllowsObjectValues { get; set; }
        }
        public enum OutcomeErrorKind { Validation, Forbidden, NotFound, Conflict }
        """;

    private const string Records = """
        public sealed record Unbindable(Thing Inner);
        public sealed record NestedBad(string Name, System.Collections.Generic.IReadOnlyList<Unbindable> Items);
        public sealed record ClearRow(Neemle.ApiLite.Clearable<Thing> Value);
        public sealed record BitRow(System.Collections.Generic.List<int[]> Bits);
        public sealed record ObjectsMap(
            [property: McpConfiguredMap(AllowsObjectValues = true)]
            System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields);
        public sealed record ArraysMap(
            [property: McpConfiguredMap(AllowsStringArrayValues = true)]
            System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields);
        public sealed record BothMap(
            [property: McpConfiguredMap(AllowsStringArrayValues = true, AllowsObjectValues = true)]
            System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields);
        public sealed record PlainMap(
            [property: McpConfiguredMap] System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields);
        public static class IfaceView
        {
            public static string Render(Thing thing) => "";
            public static System.Collections.IEnumerable Iface(Thing thing) => new object[0];
        }
        """;

    private const string Readers = """
        public static bool TryScalarMap(object a, string name, out object? value, out string error)
        { value = null; error = ""; return true; }
        public static bool TryConfiguredMap(
            object a, string name, bool arrays, bool objects, out object? value, out string error)
        { value = null; error = ""; return true; }
        public static bool TryStrictNumericInteger(object a, string name, out int? value, out string error)
        { value = null; error = ""; return true; }
        public static string Echo(
        """;

    private static string Build(string named, string parameters) =>
        NoModel(Source(
                named, parameters,
                args: ArgsBlock.Replace("public static string Echo(", Readers, StringComparison.Ordinal)))
            .Replace("public enum OutcomeErrorKind { Validation, Forbidden, NotFound, Conflict }", Stubs,
                StringComparison.Ordinal)
            .Replace("public sealed record Patch(", Records + "\n            public sealed record Patch(",
                StringComparison.Ordinal);

    private static (string Text, Diagnostic[] Diagnostics) Generate(string named, string parameters)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpShapeArms", Build(named, parameters), GeneratorCompileHarness.FrameworkReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        return (GeneratorCompileHarness.Flat(run.Text("ApiLite.McpTools.g.cs")),
            [.. run.Diagnostics.Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal))]);
    }

    // (label, named arguments, parameters, expected sentence)
    public static TheoryData<string, string, string, string> Refused_rows => new()
    {
        { "a set of records one of whose own sets cannot be read", "",
            "Guid id, System.Collections.Generic.IReadOnlyList<NestedBad>? rows", "whose member 'Inner' is" },
        { "a set of records with a clearable member", "",
            "Guid id, System.Collections.Generic.IReadOnlyList<ClearRow>? rows",
            "only Guid and int have a reading" },
        { "a set of records with a set of arrays member", "",
            "Guid id, System.Collections.Generic.IReadOnlyList<BitRow>? rows", "is none of those" },
        { "a body shape with a clearable member", "", "Guid id, ClearRow body", "only Guid and int have a reading" },
        { "a body shape with a set of arrays member", "", "Guid id, BitRow body", "is none of those" },
        { "an alias sentence on the only spelling of a configured map member",
            "AliasHints = new[] { \"fields = hint\" }", "Guid id, PlainMap body", "is the ONLY spelling" },
        { "an alias sentence on the only spelling of a plain member of a body shape",
            "AliasHints = new[] { \"name = hint\" }", "Guid id, Payload body", "is the ONLY spelling" },
        { "a parameter that is an array", "", "Guid id, int[] numbers", "which is neither an argument" },
        { "a parameter that is a nullable array", "", "Guid id, int[]? numbers", "which is neither an argument" },
        { "a Structured that returns an interface", "View = typeof(IfaceView), Structured = \"Iface\"", "Guid id",
            "a value type or void is neither" },
    };

    [Theory(DisplayName = "a member or parameter nothing can read is refused with the sentence of what it is")]
    [MemberData(nameof(Refused_rows))]
    public void A_shape_nothing_can_read_is_refused(string label, string overrides, string parameters, string sentence)
    {
        var (_, diagnostics) = Generate(Named(Parse(overrides)), parameters);

        var reported = Assert.Single(diagnostics);
        Assert.Equal("APILITE007", reported.Id);
        Assert.Contains(sentence, reported.GetMessage(), StringComparison.Ordinal);
        Assert.NotEmpty(label);
    }

    [Theory(DisplayName = "a configured map reads through the helper its opt-ins call for, and publishes the opt-ins")]
    [InlineData("ObjectsMap", "TryConfiguredMap", "AllowsObjectValues: true", "AllowsStringArrayValues")]
    [InlineData("ArraysMap", "TryConfiguredMap", "AllowsStringArrayValues: true", "AllowsObjectValues")]
    [InlineData(
        "BothMap", "TryConfiguredMap", "AllowsStringArrayValues: true, AllowsObjectValues: true", "TryScalarMap")]
    [InlineData("PlainMap", "TryScalarMap", "TryScalarMap", "TryConfiguredMap")]
    public void A_configured_map_is_read_through_the_helper_its_opt_ins_call_for(
        string shape, string helper, string published, string absent)
    {
        var (text, diagnostics) = Generate(Named(), $"Guid id, {shape} body");

        Assert.Empty(diagnostics);
        Assert.Contains("McpArgs." + helper, text, StringComparison.Ordinal);
        Assert.Contains(published, text, StringComparison.Ordinal);
        Assert.DoesNotContain(absent, text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a strict numeric argument publishes its description beside the schema it carries")]
    public void A_strict_numeric_publishes_its_description_in_its_schema()
    {
        var (text, diagnostics) = Generate(
            Named(), "Guid id, [ApiParam(\"how many\")] Neemle.ApiLite.StrictNumeric<int> count");

        Assert.Empty(diagnostics);
        Assert.Contains("TryStrictNumericInteger", text, StringComparison.Ordinal);
        Assert.Contains("\\\"description\\\":\\\"how many\\\"", text, StringComparison.Ordinal);
    }
}
