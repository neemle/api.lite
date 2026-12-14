// Section 803 provenance: APIL-101, FULL, round 3.
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class PatternAttackReviewTests
{
    private const string Validators =
        "Neemle.ApiLite.Validation.GeneratedValidation";

    private const string GeneratedFile = "ApiLite.Validators.g.cs";

    private const string NewRegex =
        "new global::System.Text.RegularExpressions.Regex(";

    private static GeneratorCompileHarness.Outcome Generate(string declarations)
    {
        var source = """
            using Neemle.ApiLite.Validation;
            namespace Probe;
            """ + "\n" + declarations;

        var compilation = GeneratorCompileHarness.Compile(
            "PatternAttackReview_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(source, path: "/proj/Probe.cs")],
            GeneratorCompileHarness.PlatformReferences());

        return GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
    }

    private static string Literal(string value) =>
        SymbolDisplay.FormatLiteral(value, quote: true);

    private static (Assembly Assembly, string Generated) Build(string declarations)
    {
        var outcome = Generate(declarations);
        Assert.Empty(outcome.Diagnostics);

        return (
            GeneratorCompileHarness.EmitAndLoad(outcome),
            GeneratorCompileHarness.Flat(outcome.Text(GeneratedFile)));
    }

    private static string? Validate(Assembly assembly, string value)
    {
        var bodyType = assembly.GetType("Probe.Body")!;
        var body = Activator.CreateInstance(bodyType)!;
        bodyType.GetProperty("Value")!.SetValue(body, value);

        var validator = assembly.GetType(Validators)!;
        var method = validator.GetMethod("Validate", [bodyType])!;
        return (string?)method.Invoke(null, [body]);
    }

    [Fact]
    public void Security_pattern_and_message_remain_literals_and_invalid_value_is_refused()
    {
        const string pattern = "^\"a\"$";
        const string message = "bad \"quote\" and \\ slash";

        var (assembly, _) = Build(
            $$"""
            public sealed class Body
            {
                [Pattern({{Literal(pattern)}}, ErrorMessage = {{Literal(message)}})]
                public string? Value { get; set; }
            }
            """);

        Assert.Null(Validate(assembly, "\"a\""));
        Assert.Equal(message, Validate(assembly, "a"));
    }

    [Fact]
    public void Speed_repeated_validation_reuses_the_same_static_regex()
    {
        var (assembly, _) = Build(
            """
            public sealed class Body
            {
                [Pattern("^a+$")]
                public string? Value { get; set; }
            }
            """);

        var validator = assembly.GetType(Validators)!;
        var holder = Assert.Single(
            validator.GetNestedTypes(BindingFlags.NonPublic));
        var field = Assert.Single(
            holder.GetFields(BindingFlags.Static | BindingFlags.NonPublic));

        Assert.True(field.IsStatic);
        Assert.True(field.IsInitOnly);

        var first = Assert.IsType<Regex>(field.GetValue(null));
        Assert.Null(Validate(assembly, "aaa"));
        Assert.NotNull(Validate(assembly, "aab"));
        Assert.Same(first, field.GetValue(null));
    }

    [Fact]
    public void Size_identical_patterns_share_one_emitted_regex()
    {
        var (_, generated) = Build(
            """
            public sealed class Body
            {
                [Pattern("^a+$")] public string? Value { get; set; }
                [Pattern("^a+$")] public string? Other { get; set; }
            }

            public sealed class SecondBody
            {
                [Pattern("^a+$")] public string? Value { get; set; }
                [Pattern("^b+$")] public string? Other { get; set; }
            }
            """);

        Assert.Equal(2, generated.Split(NewRegex).Length - 1);
    }
}
