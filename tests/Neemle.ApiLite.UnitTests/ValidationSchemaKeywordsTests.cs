using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-115: the JSON Schema members that state the rules of one member.
[Trait("Layer", "Unit")]
public sealed class ValidationSchemaKeywordsTests
{
    private const string Source = """
        #nullable enable
        using System.Collections.Generic;
        using Neemle.ApiLite.Validation;
        namespace Probe;

        public class Base
        {
            [OneOf("a")] public virtual string? Restated { get; set; }
            [OneOf("a")] public virtual string? Same { get; set; }
            [OneOf("a")] public virtual string? Thrice { get; set; }
        }

        public class Middle : Base
        {
            [OneOf("b")] public override string? Thrice { get; set; }
        }

        public sealed class Body : Middle
        {
            [OneOf("b", "c")] public override string? Restated { get; set; }
            [OneOf("a")] public override string? Same { get; set; }
            [OneOf("c")] public override string? Thrice { get; set; }

            [Required] public string Required { get; set; } = "";
            [Email] public string? Mail { get; set; }
            [Url] public string? Link { get; set; }
            [MaxLength(9), MinLength(2), Email] public string? All { get; set; }
            [Pattern("^a$"), MaxLength(50)] public string? Short { get; set; }
            [Pattern("^a$"), MaxLength(5000)] public string? Long { get; set; }
            [Pattern("^a$")] public string? Unbounded { get; set; }
            [Minimum(1), Maximum(5)] public int Range { get; set; }
            [Minimum(1.5, Exclusive = true), Maximum(2.5, Exclusive = true)] public double Open { get; set; }
            [MinItems(1), MaxItems(3)] public List<string>? Items { get; set; }
            [MinLength(-1), MaxLength(-1)] public string? Negative { get; set; }
            [Minimum(double.NaN), Maximum(double.PositiveInfinity)] public double Unbound { get; set; }
            [Check(nameof(Ok))] public string? Checked { get; set; }
            [OneOf("q\"q", "b\\b", "n\nn", "c\u0001c", "s\u2028s")] public string? Hostile { get; set; }
            [Pattern("\"\\\n\u0001\u2028")] public string? HostilePattern { get; set; }
            [MaxLength(1)] public string? One { get; set; }

            public static bool Ok(string? value) => true;
        }
        """;

    private static readonly Lazy<INamedTypeSymbol> Body = new(() =>
        GeneratorCompileHarness.Compile("Keywords", Source, GeneratorCompileHarness.PlatformReferences())
            .GetTypeByMetadataName("Probe.Body")!);

    private static IReadOnlyList<ValidationRule> Rules(string member) =>
        ValidationRules.Read(Body.Value.GetMembers(member).OfType<IPropertySymbol>().Single(), true);

    private static string Render(string member, bool publishExisting = true, string version = "3.1.0") =>
        ValidationSchemaKeywords.Render(Rules(member), publishExisting, version);

    [Theory(DisplayName = "[UC-026] each kind is stated by its keyword, in one order, and a kind with none by nothing")]
    [InlineData("Required", "")]
    [InlineData("Checked", "")]
    [InlineData("Mail", ",\"format\":\"email\"")]
    [InlineData("Link", ",\"format\":\"uri\"")]
    [InlineData("All", ",\"format\":\"email\",\"minLength\":2,\"maxLength\":9")]
    [InlineData("Short", ",\"maxLength\":50,\"pattern\":\"^a$\"")]
    [InlineData("Long", ",\"maxLength\":1000,\"pattern\":\"^a$\"")]
    [InlineData("Unbounded", ",\"maxLength\":1000,\"pattern\":\"^a$\"")]
    [InlineData("Range", ",\"minimum\":1,\"maximum\":5")]
    [InlineData("Open", ",\"exclusiveMinimum\":1.5,\"exclusiveMaximum\":2.5")]
    [InlineData("Items", ",\"minItems\":1,\"maxItems\":3")]
    [InlineData("Negative", "")]
    [InlineData("Unbound", "")]
    public void The_keywords_of_a_member(string member, string expected) => Assert.Equal(expected, Render(member));

    [Theory(DisplayName = "[UC-026] a document that does not publish them yet leaves out format of an e-mail, "
                          + "minLength and maxLength, and keeps the rest")]
    [InlineData("Mail", "")]
    [InlineData("All", "")]
    [InlineData("Link", ",\"format\":\"uri\"")]
    [InlineData("Short", ",\"maxLength\":1000,\"pattern\":\"^a$\"")]
    [InlineData("Range", ",\"minimum\":1,\"maximum\":5")]
    public void The_gated_keywords(string member, string expected) =>
        Assert.Equal(expected, Render(member, publishExisting: false));

    [Fact(DisplayName = "[UC-026] an exclusive bound is a flag in OpenAPI 3.0")]
    public void Exclusive_bounds_in_3_0() =>
        Assert.Equal(
            ",\"minimum\":1.5,\"exclusiveMinimum\":true,\"maximum\":2.5,\"exclusiveMaximum\":true",
            Render("Open", version: "3.0.3"));

    [Theory(DisplayName = "[UC-026] a rule restated on an override is stated with the one it overrides, never as a "
                          + "second member of one name")]
    [InlineData("Restated", ",\"enum\":[\"b\",\"c\"],\"allOf\":[{\"enum\":[\"a\"]}]")]
    [InlineData("Same", ",\"enum\":[\"a\"]")]
    [InlineData("Thrice", ",\"enum\":[\"c\"],\"allOf\":[{\"enum\":[\"b\"]},{\"enum\":[\"a\"]}]")]
    public void A_restated_rule(string member, string expected) => Assert.Equal(expected, Render(member));

    [Theory(DisplayName = "[UC-026] a rule that carries no value states nothing")]
    [InlineData("oneOf")]
    [InlineData("pattern")]
    public void A_rule_without_arguments(string kind) =>
        Assert.Equal("", ValidationSchemaKeywords.Render(
            [new ValidationRule(kind, "V", "v", [], "", "")], true, "3.1.0"));

    [Fact(DisplayName = "[UC-026] a count below zero is left out")]
    public void A_negative_count() =>
        Assert.Equal("", ValidationSchemaKeywords.Render(
            [new ValidationRule("minItems", "V", "v", ["-1"], "", "")], true, "3.1.0"));

    private static void AssertNoMemberTwice(JsonElement element)
    {
        Assert.Equal(element.EnumerateObject().Count(), element.EnumerateObject().Select(m => m.Name).Distinct().Count());
    }

    [Theory(DisplayName = "[SEC][UC-026] a hostile value is written as one escaped JSON string")]
    [InlineData("Hostile", "enum")]
    [InlineData("HostilePattern", "pattern")]
    public void Hostile_values_are_escaped(string member, string keyword)
    {
        using var schema = JsonDocument.Parse("{\"type\":\"string\"" + Render(member) + "}");

        AssertNoMemberTwice(schema.RootElement);
        var stated = schema.RootElement.GetProperty(keyword);
        var values = stated.ValueKind == JsonValueKind.Array
            ? stated.EnumerateArray().Select(v => v.GetString()!).ToArray()
            : [stated.GetString()!];
        Assert.Equal(Rules(member).Single().Args.ToArray(), values);
    }

    [Theory(DisplayName = "[UC-026] the registry says how far each keyword states its rule")]
    [InlineData("required", "approximate")]
    [InlineData("email", "approximate")]
    [InlineData("minLength", "approximate")]
    [InlineData("maxLength", "approximate")]
    [InlineData("minimum", "approximate")]
    [InlineData("maximum", "approximate")]
    [InlineData("oneOf", "exact")]
    [InlineData("pattern", "approximate")]
    [InlineData("minItems", "exact")]
    [InlineData("maxItems", "exact")]
    [InlineData("check", "none")]
    [InlineData("valid", "none")]
    [InlineData("url", "approximate")]
    [InlineData("nope", null)]
    public void The_fidelity_of_a_kind(string kind, string? expected) =>
        Assert.Equal(expected, ValidationKinds.Fidelity(kind));

    [Fact(DisplayName = "[UC-026] the longest value published for a pattern is the longest the validator takes")]
    public void The_pattern_limit_is_one_number() =>
        Assert.Equal(ValidationPattern.MaxValueLength, ValidationSchemaKeywords.PatternValueLimit);

    private const string Single = """
        #nullable enable
        using Neemle.ApiLite.Validation;
        namespace Probe;

        public sealed class One { [MaxLength(1)] public string? V { get; set; } }
        """;

    // JSON Schema counts code points and the validator UTF-16 units, so maxLength is approximate.
    [Fact(DisplayName = "[UC-026] one supplementary character is one code point and two UTF-16 units")]
    public void Length_fidelity()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("KeywordLength", Single, GeneratorCompileHarness.PlatformReferences()),
            new ValidationGenerator());
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        var type = assembly.GetType("Probe.One")!;
        var body = Activator.CreateInstance(type)!;
        type.GetProperty("V")!.SetValue(body, "\U0001F600");
        var validate = assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!
            .GetMethod("Validate", [type])!;

        Assert.Single("\U0001F600".EnumerateRunes());
        Assert.Equal("V must be at most 1 characters", validate.Invoke(null, [body]));
    }
}
