using System.Collections.Immutable;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): ApiParams.Violation says why a declaration of [ApiParam] cannot be published, one
// sentence per rule, and says nothing for a declaration that can. Called on the model directly, so every rule and every
// operand of every condition is reached without compiling a source for each.
[Trait("Layer", "Unit")]
public sealed class ApiParamsViolationTests
{
    private static readonly ApiParamDoc Plain =
        new("a description", [], null, null, null, null, null, null, null, false);

    private static ApiParamVocabulary Vocabulary(
        bool isEnum = true, bool flags = false, bool aliases = false, params string[] members) =>
        new("N.Phase", isEnum, flags, aliases, ImmutableArray.CreateRange(members));

    private static void Says(
        string? expected, ApiParamDoc doc, ApiParamCapacity capacity = ApiParamCapacity.Text, bool multiple = false)
    {
        var said = ApiParams.Violation(doc, capacity, multiple);

        if (expected is null) Assert.Null(said);
        else Assert.Contains(expected, said, StringComparison.Ordinal);
    }

    public static TheoryData<string, string?> Vocabularies => new()
    {
        { "", "without naming a type" },
        { "flags", "which is [Flags]" },
        { "notEnum", "which is not an enum" },
        { "aliases", "two members share one underlying value" },
        { "empty", "an enum with no members" },
        { "both", "Values and ValuesFrom both declare" },
        { "fine", null },
    };

    [Theory(DisplayName = "a vocabulary read off a type is refused when it is empty, flags, not an enum, aliased or "
                          + "doubled")]
    [MemberData(nameof(Vocabularies))]
    public void A_vocabulary_is_checked(string defect, string? expected)
    {
        var vocabulary = defect switch
        {
            "" => Vocabulary() with { TypeName = "" },
            "flags" => Vocabulary(flags: true, members: "a"),
            "notEnum" => Vocabulary(isEnum: false, members: "a"),
            "aliases" => Vocabulary(aliases: true, members: "a"),
            "empty" => Vocabulary(),
            _ => Vocabulary(members: ["a", "b"]),
        };
        var doc = Plain with
        {
            ValuesFrom = vocabulary,
            Values = defect == "both" ? ImmutableArray.Create("x") : default,
        };

        Says(expected, doc);
    }

    public static TheoryData<string, string?> Operands => new()
    {
        { "values", "describe TEXT" },
        { "from", "describe TEXT" },
        { "minLength", "describe TEXT" },
        { "maxLength", "describe TEXT" },
        { "format", "describe TEXT" },
        { "minimum", "describe a NUMBER" },
        { "none", null },
    };

    [Theory(DisplayName = "each of the five text operands alone makes the declaration text, and refuses a parameter "
                          + "that does not bind as text")]
    [MemberData(nameof(Operands))]
    public void Each_text_operand_needs_a_text_parameter(string operand, string? expected)
    {
        var doc = operand switch
        {
            "values" => Plain with { Values = ["a"] },
            "from" => Plain with { ValuesFrom = Vocabulary(members: ["a", "b"]) },
            "minLength" => Plain with { MinLength = 1 },
            "maxLength" => Plain with { MaxLength = 1 },
            "format" => Plain with { Format = "uuid" },
            "minimum" => Plain with { Minimum = 1 },
            _ => Plain,
        };

        Says(expected, doc, ApiParamCapacity.None);
    }

    [Theory(DisplayName = "a number bound on a parameter that does not bind as a number is refused, a finite one is "
                          + "not, NaN and infinity never are")]
    [InlineData(1d, null, 2, null)]
    [InlineData(null, 1d, 1, "describe a NUMBER")]
    [InlineData(double.NaN, null, 2, "must be finite numbers")]
    [InlineData(null, double.PositiveInfinity, 2, "must be finite numbers")]
    [InlineData(1d, double.NegativeInfinity, 2, "must be finite numbers")]
    public void A_number_bound_needs_a_number_parameter(
        double? minimum, double? maximum, int capacity, string? said) =>
        Says(said, Plain with { Minimum = minimum, Maximum = maximum }, (ApiParamCapacity)capacity);

    [Theory(DisplayName = "Single is refused on a parameter that binds one value, and a format outside the "
                          + "vocabulary has no check behind it")]
    [InlineData(true, false, null, "Single says the parameter accepts at most ONE occurrence")]
    [InlineData(true, true, null, null)]
    [InlineData(false, false, "uuid", null)]
    [InlineData(false, false, "date", null)]
    [InlineData(false, false, "date-time", null)]
    [InlineData(false, false, "email", "Format 'email' has no check behind it")]
    public void Single_and_format_are_checked(bool single, bool multiple, string? format, string? said)
    {
        Says(said, Plain with { Single = single, Format = format }, ApiParamCapacity.Text, multiple);
    }

    [Fact(DisplayName = "a description the placeholders could not render is refused with the reason it carries")]
    public void An_unrenderable_description_is_refused()
    {
        Says("the description cannot be rendered: no braces here", Plain with { DescriptionError = "no braces here" });
    }

    public static TheoryData<string, string?> Silences => new()
    {
        { "nothing", "the declaration says nothing" },
        { "values", "the description is empty" },
        { "minLength", "the description is empty" },
        { "maxLength", "the description is empty" },
        { "format", "the description is empty" },
        { "single", null },
        { "described", null },
    };

    [Theory(DisplayName = "an empty description is refused when nothing is constrained, and when what is "
                          + "constrained is a value; arity alone may stand without prose")]
    [MemberData(nameof(Silences))]
    public void An_empty_description_needs_a_reason_to_stand(string constraint, string? expected)
    {
        var bare = Plain with { Description = "  " };
        var doc = constraint switch
        {
            "values" => bare with { Values = ["a"] },
            "minLength" => bare with { MinLength = 1 },
            "maxLength" => bare with { MaxLength = 1 },
            "format" => bare with { Format = "uuid" },
            "single" => bare with { Single = true },
            "described" => Plain with { MinLength = 1 },
            _ => bare,
        };

        Says(expected, doc, ApiParamCapacity.Text, multiple: true);
    }

    [Theory(DisplayName = "an empty description is refused for a number bound too")]
    [InlineData(true)]
    [InlineData(false)]
    public void An_empty_description_is_refused_for_a_number_bound(bool minimum)
    {
        var doc = Plain with
        {
            Description = "",
            Minimum = minimum ? 1 : null,
            Maximum = minimum ? null : 1,
        };

        Says("the description is empty", doc, ApiParamCapacity.Number);
    }

    [Theory(DisplayName = "a format reads as prose in the refusal that names it")]
    [InlineData("uuid", "a UUID")]
    [InlineData("date", "a date in yyyy-MM-dd form")]
    [InlineData("date-time", "an ISO-8601 date-time")]
    [InlineData("email", "of the form email")]
    public void A_format_has_prose(string format, string prose) =>
        Assert.Equal(prose, ApiParams.FormatProse(format));

    [Theory(DisplayName = "the capacity of a parameter follows its kind and its type")]
    [InlineData("route", null, "System.Guid", 0)]
    [InlineData("route", null, "System.Guid?", 0)]
    [InlineData("route", null, "string", 1)]
    [InlineData("body", null, "string", 0)]
    [InlineData("query", "string", "string", 1)]
    [InlineData("query", "multi", "string", 1)]
    [InlineData("query", "decimal", "decimal", 2)]
    [InlineData("query", "int", "int", 2)]
    [InlineData("query", "long", "long", 2)]
    [InlineData("query", "double", "double", 2)]
    [InlineData("query", "float", "float", 2)]
    [InlineData("query", "guid", "System.Guid", 0)]
    [InlineData("query", null, "string", 0)]
    [InlineData("header", null, "string", 0)]
    [InlineData("query", "bool", "bool", 0)]
    public void Capacity_follows_kind_and_type(string kind, string? query, string type, int expected) =>
        Assert.Equal(expected, (int)ApiParams.CapacityOf(kind, query, type));

    [Fact(DisplayName = "a description is written as a JSON string: a quote, a backslash and every control character "
                        + "(and DEL) are escaped, and nothing else is")]
    public void A_description_is_escaped_as_JSON() =>
        Assert.Equal(
            ",\"description\":\"a \\\"b\\\" \\\\ \\u000a\\u007f\\u001f é {x}\"",
            ApiParams.DescriptionJson(Plain with { Description = "a \"b\" \\ \n\u007f\u001f é {x}" }));

    [Fact(DisplayName = "a description is published as JSON only when it says something, and only the keywords "
                        + "that are set")]
    public void Schema_keywords_follow_the_declaration()
    {
        var all = Plain with
        {
            Format = "uuid", Values = ["a", "b"], MinLength = 1, MaxLength = 2, Minimum = 3, Maximum = 4,
        };

        Assert.Equal("", ApiParams.DescriptionJson(null));
        Assert.Equal("", ApiParams.DescriptionJson(Plain with { Description = "" }));
        Assert.Equal(",\"description\":\"a description\"", ApiParams.DescriptionJson(Plain));
        Assert.Equal("", ApiParams.SchemaKeywordsJson(null));
        Assert.Equal("", ApiParams.SchemaKeywordsJson(Plain));
        Assert.Equal(
            ",\"format\":\"uuid\",\"enum\":[\"a\",\"b\"],\"minLength\":1,\"maxLength\":2,\"minimum\":3,\"maximum\":4",
            ApiParams.SchemaKeywordsJson(all));
    }
}
