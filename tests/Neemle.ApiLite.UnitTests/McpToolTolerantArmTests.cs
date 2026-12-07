using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpToolFixture;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): declarations the compiler refuses or a lookalike attribute makes legal, which the
// generator must still answer with its own refusal and never with an exception, and the empty [ApiParam] sentence of
// an argument, which publishes no hint. Compile errors are NOT asserted away here: the generator runs on a compilation
// that has them, as it does in an editor.
[Trait("Layer", "Unit")]
public sealed class McpToolTolerantArmTests
{
    private const string StrictReaders = """
        public static bool TryStrictNumericInteger(object a, string name, out int? value, out string error)
        { value = null; error = ""; return true; }
        public static string Echo(
        """;

    private static (string Text, Diagnostic[] Diagnostics) Tolerant(string source)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpTolerant", source, GeneratorCompileHarness.FrameworkReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        return (GeneratorCompileHarness.Flat(run.Text("ApiLite.McpTools.g.cs")),
            [.. run.Diagnostics.Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal))]);
    }

    [Fact(DisplayName = "a returned expression that is a call with no method behind it stands the refusal check down")]
    public void A_returned_call_with_no_method_is_not_followed()
    {
        var (_, diagnostics) = Tolerant(Source(
            Named(("PublishedRefusals", "new[] { \"anything\" }")), body: "{ return nameof(id); }",
            asynchronous: "async "));

        Assert.Empty(diagnostics);
    }

    // (label, constructor parameter, argument)
    public static TheoryData<string, string, string> Odd_scopes => new()
    {
        { "a null the constructor takes as an object", "object? scope", "null" },
        { "an array the constructor takes whole", "int[] scope", "new[] { 1 }" },
        { "a number that names no member of the enum", "McpTenancyClass scope", "(McpTenancyClass)7" },
        { "a name the constructor takes as a string", "string scope", "\"Bound\"" },
    };

    [Theory(DisplayName = "a tenancy declaration whose first argument names no class is refused, never thrown on")]
    [MemberData(nameof(Odd_scopes))]
    public void A_scope_that_names_no_class_is_refused(string label, string parameter, string argument)
    {
        var type = parameter.Split(' ')[0];
        var source = Source(Named()).Replace(
                "McpTenancyAttribute(McpTenancyClass scope)", $"McpTenancyAttribute({parameter})",
                StringComparison.Ordinal)
            .Replace("public McpTenancyClass Scope { get; } = scope;", $"public {type} Scope {{ get; }} = scope;",
                StringComparison.Ordinal)
            .Replace("McpTenancyClass.TenantFree, Reason", $"{argument}, Reason", StringComparison.Ordinal);

        var (_, diagnostics) = Tolerant(source);

        var reported = Assert.Single(diagnostics);
        Assert.Contains("the class is not Bound, Resolved or TenantFree", reported.GetMessage(),
            StringComparison.Ordinal);
        Assert.NotEmpty(label);
    }

    private static string WithStrict(string parameters) =>
        Source(
                Named(), parameters,
                args: ArgsBlock.Replace("public static string Echo(", StrictReaders, StringComparison.Ordinal))
            .Replace(
                "public enum OutcomeErrorKind",
                "public readonly struct StrictNumeric<T> { }\n public enum OutcomeErrorKind",
                StringComparison.Ordinal);

    // (label, parameters, the argument entry the catalogue must hold, whether a description is published)
    public static TheoryData<string, string, string, bool> Hints => new()
    {
        { "an empty sentence on a plain argument", "Guid id, [ApiParam(\"\")] string? title",
            "\"title\", \"string\", false, null", false },
        { "an empty sentence on a strict numeric", "Guid id, [ApiParam(\"\")] Neemle.ApiLite.StrictNumeric<int> n",
            "\"n\", \"integer\", false, null", false },
        { "no sentence on a strict numeric", "Guid id, Neemle.ApiLite.StrictNumeric<int> n",
            "\"n\", \"integer\", false, null", false },
        { "a sentence on a strict numeric", "Guid id, [ApiParam(\"how many\")] Neemle.ApiLite.StrictNumeric<int> n",
            "\"n\", \"integer\", false, \"how many\"", true },
    };

    [Theory(DisplayName = "an argument publishes a hint only when its sentence says something")]
    [MemberData(nameof(Hints))]
    public void An_empty_sentence_publishes_no_hint(string label, string parameters, string entry, bool described)
    {
        var (text, diagnostics) = Tolerant(WithStrict(parameters));

        Assert.Empty(diagnostics);
        Assert.Contains(entry, text, StringComparison.Ordinal);
        Assert.Equal(described, text.Contains("\\\"description\\\"", StringComparison.Ordinal));
        Assert.NotEmpty(label);
    }
    private const string Hidden =
        "public sealed record Hidden(string Name) { [Neemle.ApiLite.Validation.Required] public static string? Shared "
        + "{ get; set; } }";

    [Theory(DisplayName = "a body shape is validated only when a rule on it can be read: a rule on a static property "
                          + "is no rule the validator checks")]
    [InlineData("Checked body", true)]
    [InlineData("Hidden body", false)]
    public void A_body_whose_only_rules_cannot_be_read_gets_no_validator_call(string parameters, bool called)
    {
        var (text, diagnostics) = Tolerant(Source(Named(), "Guid id, " + parameters, second: Hidden));

        Assert.Empty(diagnostics);
        Assert.Equal(called, text.Contains("GeneratedValidation", StringComparison.Ordinal));
    }
}
