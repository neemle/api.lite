using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-39: a property of the type itself that carries a validation rule but that the generated validator cannot read as
// d.Name (private, protected, a private getter, static, set-only, an indexer) used to make ApiLite.Validators.g.cs fail
// to compile (CS0122, CS0176, CS0154, and for an indexer GEN003). The rule is now left out and reported with APILITE032
// at the property; a readable sibling is still validated.
[Trait("Layer", "Unit")]
public sealed class PrivateRequiredPropertyTests
{
    public static TheoryData<string, string> Unreadable => new()
    {
        { "Hidden", "[Neemle.ApiLite.Validation.Required] private string Hidden { get; set; } = \"\";" },
        { "Guarded", "[Neemle.ApiLite.Validation.Required] protected string Guarded { get; set; } = \"\";" },
        { "PrivateGet", "[Neemle.ApiLite.Validation.Required] public string PrivateGet { private get; set; } = \"\";" },
        { "Shared", "[Neemle.ApiLite.Validation.Required] public static string Shared { get; set; } = \"\";" },
        { "SetOnly", "[Neemle.ApiLite.Validation.Required] public string SetOnly { set { } }" },
        { "this", "[Neemle.ApiLite.Validation.Required] public string this[int index] { get => \"\"; set { } }" },
    };

    private static string Source(string property) => $$"""
        namespace Wire;

        public class Body
        {
            {{property}}

            [Neemle.ApiLite.Validation.Required]
            public string Other { get; set; } = "";
        }

        public class Lonely
        {
            {{property.Replace("Body", "Lonely")}}
        }
        """;

    private static (Compilation Output, Diagnostic[] Diagnostics, string Validators) Generate(string property)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "PrivateRequired", Source(property), GeneratorCompileHarness.ShippedReferences());
        var (output, diagnostics, _) = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
        var validators = string.Concat(output.SyntaxTrees.Select(t => t.ToString())
            .Where(t => t.Contains("class GeneratedValidation", StringComparison.Ordinal)));
        return (output, [.. diagnostics], validators);
    }

    [Theory(DisplayName = "an unreadable property with a rule makes no rule: the generated validator compiles and the readable sibling is validated")]
    [MemberData(nameof(Unreadable))]
    public void The_validator_compiles_and_the_sibling_is_validated(string name, string property)
    {
        var (output, diagnostics, validators) = Generate(property);

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, $"{name}: " + string.Join(" | ", errors.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Contains("Other is required", validators, StringComparison.Ordinal);
        Assert.DoesNotContain(name == "this" ? "d[" : "d." + name, validators, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the rule that is left out is reported with APILITE032 at the property, once for each type that declares it")]
    [MemberData(nameof(Unreadable))]
    public void The_skipped_rule_is_reported_at_the_property(string name, string property)
    {
        var (_, diagnostics, _) = Generate(property);

        var reported = diagnostics.Where(d => d.Id == "APILITE032").ToList();
        Assert.Equal(2, reported.Count);
        Assert.All(reported, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
        Assert.All(reported, d => Assert.Contains($"'{(name == "this" ? "this[]" : name)}'", d.GetMessage(), StringComparison.Ordinal));
        Assert.All(reported, d => Assert.True(
            d.Location.IsInSource && d.Location.SourceTree!.ToString().Substring(
                d.Location.SourceSpan.Start, d.Location.SourceSpan.Length) == (name == "this" ? "this" : name),
            "the warning is not located at the property name"));
    }

    [Theory(DisplayName = "a type whose only rule is on an unreadable property gets no validator")]
    [MemberData(nameof(Unreadable))]
    public void A_type_with_only_the_unreadable_property_has_no_validator(string name, string property)
    {
        var (output, _, validators) = Generate(property.Replace("Other", "Other"));

        var lonely = output.GetTypeByMetadataName("Wire.Lonely")!;
        Assert.False(ValidationGenerator.HasValidator(lonely), name);
        Assert.DoesNotContain("Wire.Lonely", validators, StringComparison.Ordinal);
        Assert.Contains("Wire.Body", validators, StringComparison.Ordinal);
    }
}
