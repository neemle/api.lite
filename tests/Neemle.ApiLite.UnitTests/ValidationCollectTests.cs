using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

// APIL-126 (APIL-72 L26a): with ApiLiteValidationErrors=list every validator type gets Collect (and CollectRest where it
// has ValidateRest), with the conditions and the texts of Validate. The [Valid] cascade is ValidationCollectNestedTests.
[Trait("Layer", "Unit")]
public sealed class ValidationCollectTests
{
    private const string Source = """
        using System.Collections.Generic;
        using System.Text.Json.Serialization;
        using Neemle.ApiLite.Validation;
        namespace Collected;

        public sealed class Inner
        {
            [Required] public string? Deep { get; set; } = "d";
        }

        public sealed class Flat
        {
            public static int Calls;

            [Required] public string? Name { get; set; } = "ann";
            [Email] public string Mail { get; set; } = "a@bc.de";
            [Url] public string Site { get; set; } = "https://example.org/";

            [MinLength(2), MaxLength(4, ErrorMessage = "{Field} is too long", Code = "long")]
            [JsonPropertyName("the_tag")]
            public string Tag { get; set; } = "ab";

            [Minimum(2), Maximum(4)] public int Count { get; set; } = 3;
            [OneOf("a", "b")] public string? Kind { get; set; }
            [MinItems(1), MaxItems(2)] public List<string>? Items { get; set; } = new() { "i" };
            [Required, Check(nameof(Even))] public string? Paired { get; set; } = "ab";
            [Pattern("^x+$"), Check(nameof(Explodes))] public string Marks { get; set; } = "x";

            [Check(nameof(Reason))]
            [JsonPropertyName("user_note")]
            public string? Note { get; set; }

            [Valid] public Inner? Nested { get; set; } = new();

            public static bool Even(string? value)
            {
                Calls++;
                return value!.Length % 2 == 0;
            }

            public static bool Explodes(string value) =>
                value.StartsWith('x') ? true : throw new System.InvalidOperationException("handed a refused value");

            public static string? Reason(string? value)
            {
                Calls++;
                return value == "bad" ? "the note is bad" : null;
            }
        }

        public sealed class Renamed
        {
            [Required, JsonPropertyName("custom")] public string? A { get; set; }
        }
        """;

    private static GeneratorCompileHarness.Outcome Run(string? errors)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (errors is not null) values["build_property.ApiLiteValidationErrors"] = errors;
        return GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "Collected", Source, GeneratorCompileHarness.PlatformReferences(), uniqueName: errors == "list"),
            new BuildProperties(values), new ValidationGenerator());
    }

    private static readonly Lazy<Assembly> Listed = new(() => GeneratorCompileHarness.EmitAndLoad(Run("list")));

    private static object Body(string type, params (string Property, object? Value)[] values)
    {
        var declared = Listed.Value.GetType("Collected." + type)!;
        var body = Activator.CreateInstance(declared)!;
        foreach (var (property, value) in values) declared.GetProperty(property)!.SetValue(body, value);
        return body;
    }

    private static MethodInfo? Method(string name, Type body, params Type[] more) =>
        Listed.Value.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!.GetMethod(
            name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, [body, .. more]);

    private static ValidationError[] Collect(
        object body, string method = "Collect", ValidationErrorSink? into = null)
    {
        var sink = into ?? new ValidationErrorSink();
        Method(method, body.GetType(), typeof(ValidationErrorSink))!.Invoke(null, [body, sink]);
        return [.. sink.Errors];
    }

    private static string? Validate(object body, string method = "Validate") =>
        (string?)Method(method, body.GetType())!.Invoke(null, [body]);

    private static int Calls
    {
        get => (int)Listed.Value.GetType("Collected.Flat")!.GetField("Calls")!.GetValue(null)!;
        set => Listed.Value.GetType("Collected.Flat")!.GetField("Calls")!.SetValue(null, value);
    }

    private static object Broken() => Body(
        "Flat", ("Name", null), ("Mail", "no"), ("Site", "no"), ("Tag", "a"), ("Count", 1), ("Kind", "z"),
        ("Items", new List<string>()), ("Paired", null), ("Marks", "y"), ("Note", "bad"));

    [Fact(DisplayName = "[UC-027] every broken rule is collected in declaration order, with its wire name, its code "
                        + "and the text of first-error mode")]
    public void Every_rule_is_collected_in_order() =>
        Assert.Equal(
            new ValidationError[]
            {
                new("name", "required", "Name is required"),
                new("mail", "email", "Mail must be a valid email"),
                new("site", "url", "Site must be a valid URL"),
                new("tag", "minLength", "Tag must be at least 2 characters"),
                new("count", "minimum", "Count must be at least 2"),
                new("kind", "oneOf", "Kind must be one of: a, b"),
                new("items", "minItems", "Items must have at least 1 items"),
                new("paired", "required", "Paired is required"),
                new("marks", "pattern", "Marks is not in the expected format"),
                new("note", "check", "the note is bad"),
            },
            Collect(Broken()));

    [Fact(DisplayName = "[UC-027] the upper bounds, a custom code and a bool check are collected with their texts")]
    public void The_other_rules_are_collected() =>
        Assert.Equal(
            new ValidationError[]
            {
                new("tag", "long", "tag is too long"),
                new("count", "maximum", "Count must be at most 4"),
                new("items", "maxItems", "Items must have at most 2 items"),
                new("paired", "check", "Paired is not valid"),
            },
            Collect(Body(
                "Flat", ("Tag", "abcde"), ("Count", 5), ("Items", new List<string> { "a", "b", "c" }),
                ("Paired", "abc"))));

    [Fact(DisplayName = "[UC-027] CollectRest names each field, and {Field}, as the REST body does")]
    public void The_REST_names_are_collected() =>
        Assert.Equal(
            new ValidationError[]
            {
                new("the_tag", "long", "the_tag is too long"),
                new("user_note", "check", "the note is bad"),
            },
            Collect(Body("Flat", ("Tag", "abcde"), ("Note", "bad")), "CollectRest"));

    [Fact(DisplayName = "[UC-027] in list mode a renamed member with no {Field} in a text still has its REST name")]
    public void A_renamed_member_has_its_REST_name()
    {
        var body = Body("Renamed");

        Assert.Equal("a", Assert.Single(Collect(body)).Field);
        Assert.Equal("custom", Assert.Single(Collect(body, "CollectRest")).Field);
    }

    [Theory(DisplayName = "[UC-027] the first collected text is what Validate returns")]
    [InlineData("Name", null)]
    [InlineData("Mail", "no")]
    [InlineData("Site", "no")]
    [InlineData("Tag", "a")]
    [InlineData("Tag", "abcde")]
    [InlineData("Kind", "z")]
    [InlineData("Paired", null)]
    [InlineData("Paired", "abc")]
    [InlineData("Marks", "y")]
    [InlineData("Note", "bad")]
    [InlineData("Note", "good")]
    public void The_first_text_agrees(string property, string? value)
    {
        var body = Body("Flat", (property, value));

        Assert.Equal(Validate(body), Collect(body).FirstOrDefault()?.Message);
        Assert.Equal(Validate(body, "ValidateRest"), Collect(body, "CollectRest").FirstOrDefault()?.Message);
    }

    [Fact(DisplayName = "[SEC][UC-027] a check is not handed a value another rule of its member refused, and runs "
                        + "once for a value that passed them")]
    public void A_check_runs_once_and_only_after_its_member_passed()
    {
        Calls = 0;
        var refused = Collect(Body("Flat", ("Paired", null), ("Marks", "y")));

        Assert.Equal(new[] { "required", "pattern" }, refused.Select(e => e.Code).ToArray());
        // Note has no rule before its check, so it is the only method called.
        Assert.Equal(1, Calls);

        Calls = 0;
        Assert.Empty(Collect(Body("Flat")));
        Assert.Equal(2, Calls);
    }

    [Fact(DisplayName = "[SEC][UC-027] Collect returns once the sink dropped an error: no later check runs")]
    public void Collect_stops_at_a_truncated_sink()
    {
        var sink = new ValidationErrorSink();
        for (var i = 0; i < ValidationErrorSink.Cap; i++) sink.Add("f", "c", "m");
        Calls = 0;

        var collected = Collect(Body("Flat", ("Name", null), ("Note", "bad")), into: sink);

        Assert.Equal((ValidationErrorSink.Cap, true, 0), (collected.Length, sink.Truncated, Calls));
    }

    [Theory(DisplayName = "[SEC][UC-027] a sink that already dropped an error is left at once: no check runs")]
    [InlineData("Collect")]
    [InlineData("CollectRest")]
    public void A_truncated_sink_runs_no_check(string method)
    {
        var sink = new ValidationErrorSink();
        for (var i = 0; i <= ValidationErrorSink.Cap; i++) sink.Add("f", "c", "m");
        Calls = 0;

        var collected = Collect(Body("Flat", ("Note", "bad")), method, sink);

        Assert.Equal((ValidationErrorSink.Cap, true, 0), (collected.Length, sink.Truncated, Calls));
    }

    [Fact(DisplayName = "[SEC][UC-027] the errors of a sink are a read-only view of what it holds")]
    public void The_errors_cannot_be_changed()
    {
        var sink = new ValidationErrorSink();
        var errors = sink.Errors;
        sink.Add("f", "c", "m");

        Assert.Single(errors);
        var list = Assert.IsAssignableFrom<IList<ValidationError>>(errors);
        Assert.Throws<NotSupportedException>(() => list.Clear());
    }

    [Fact(DisplayName = "[UC-027] a [Valid] member is collected under its path, as Validate cascades into it")]
    public void A_nested_object_is_collected()
    {
        var inner = Activator.CreateInstance(Listed.Value.GetType("Collected.Inner")!)!;
        inner.GetType().GetProperty("Deep")!.SetValue(inner, null);
        var body = Body("Flat", ("Nested", inner));

        Assert.Equal("Deep is required", Validate(body));
        Assert.Equal("nested.deep", Assert.Single(Collect(body)).Field);
        Assert.Equal("deep", Assert.Single(Collect(inner)).Field);
    }

    [Theory(DisplayName = "[UC-027] the default mode emits no Collect and writes the same bytes as when the property "
                          + "is absent")]
    [InlineData(null)]
    [InlineData("first")]
    public void The_default_mode_emits_none(string? errors)
    {
        var generated = Run(errors).Text("ApiLite.Validators.g.cs");

        Assert.DoesNotContain("Collect(", generated, Ordinal);
        Assert.DoesNotContain("CollectRest", generated, Ordinal);
        Assert.DoesNotContain("ValidationErrorSink", generated, Ordinal);
        Assert.Equal(Run(null).Text("ApiLite.Validators.g.cs"), generated);
    }
}
