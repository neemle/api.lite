// APIL-85 (APIL-72 L02): the message template language of a validation rule, parsed and resolved
using System.Globalization;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// What a template means: which texts are refused and how, and what the resolved text is. Nothing here reads the
// generator's output: Parse and Resolve are the whole surface and their results are compared as plain text.
[Trait("Layer", "Unit")]
public sealed class MessageTemplateTests
{
    private const TemplatePlaceholder All = TemplatePlaceholder.All;

    // A literal reads as its text, a placeholder as <Name>: one string shows the whole segment list.
    private static string Show(IEnumerable<TemplateSegment> segments) => string.Concat(segments.Select(s =>
        s.Placeholder == TemplatePlaceholder.None ? s.Text : "<" + s.Placeholder + ">"));

    private static IReadOnlyList<TemplateSegment> Segments(string template, TemplatePlaceholder allowed = All)
    {
        var parsed = MessageTemplate.Parse(template, allowed);
        Assert.Null(parsed.Error);
        return parsed.Segments;
    }

    private static TemplateError Refused(string template, TemplatePlaceholder allowed = All)
    {
        var parsed = MessageTemplate.Parse(template, allowed);
        Assert.NotNull(parsed.Error);
        Assert.Empty(parsed.Segments);
        return parsed.Error.Value;
    }

    private static string Resolved(string template, TemplateValues values) =>
        Show(MessageTemplate.Resolve(Segments(template), values));

    private static TemplateValues Sample() => new()
    {
        Name = "Title", Min = 3, Max = 10, Values = new[] { "red", "green" }, Pattern = "^[a-z]+$",
    };

    // A culture that writes a decimal comma and groups with a dot, as the current culture of the thread. The test
    // proves first that this culture does change a plain ToString, so a green result is not a harness that never
    // reached the comma.
    private static void UnderCommaCulture(Action body)
    {
        var comma = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        comma.NumberFormat.NumberDecimalSeparator = ",";
        comma.NumberFormat.NumberGroupSeparator = ".";
        comma.NumberFormat.NegativeSign = "~";
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = comma;
        try
        {
            Assert.Equal("1,5", 1.5.ToString());
            body();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact(DisplayName = "[UC-024] a template with no placeholder is one literal segment")]
    public void A_plain_text_is_one_literal()
    {
        var segments = Segments("Title is required");
        var only = Assert.Single(segments);
        Assert.Equal(TemplatePlaceholder.None, only.Placeholder);
        Assert.Equal("Title is required", only.Text);
    }

    [Fact(DisplayName = "[UC-024] the empty template parses to no segment and resolves to the empty text")]
    public void The_empty_template_is_nothing()
    {
        Assert.Empty(Segments(""));
        Assert.Equal("", Resolved("", Sample()));
    }

    [Theory(DisplayName = "[UC-024] each of the six placeholders is known when it is allowed")]
    [InlineData("Name")]
    [InlineData("Field")]
    [InlineData("Min")]
    [InlineData("Max")]
    [InlineData("Values")]
    [InlineData("Pattern")]
    public void A_known_placeholder_is_one_placeholder_segment(string name)
    {
        var expected = Enum.Parse<TemplatePlaceholder>(name);
        var only = Assert.Single(Segments("{" + name + "}", expected));
        Assert.Equal(expected, only.Placeholder);
        Assert.Equal(name, only.Text);
    }

    [Fact(DisplayName = "[UC-024] literals and placeholders keep their order")]
    public void Segments_keep_the_order_of_the_template()
    {
        Assert.Equal("<Name> must be between <Min> and <Max>, got <Field>",
            Show(Segments("{Name} must be between {Min} and {Max}, got {Field}")));
    }

    [Theory(DisplayName = "[UC-024] {{ and }} write one brace and never open or close a placeholder")]
    [InlineData("{{", "{")]
    [InlineData("}}", "}")]
    [InlineData("{{Name}}", "{Name}")]
    [InlineData("a {{ b }} c", "a { b } c")]
    [InlineData("{{{{", "{{")]
    [InlineData("}}}}", "}}")]
    [InlineData("}}{{", "}{")]
    public void A_doubled_brace_is_one_literal_brace(string template, string text)
    {
        var only = Assert.Single(Segments(template));
        Assert.Equal(TemplatePlaceholder.None, only.Placeholder);
        Assert.Equal(text, only.Text);
    }

    [Theory(DisplayName = "[UC-024] braces at the start, at the end and side by side")]
    [InlineData("{Name} is bad", "<Name> is bad")]
    [InlineData("bad {Name}", "bad <Name>")]
    [InlineData("{Name}", "<Name>")]
    [InlineData("{{{Name}}}", "{<Name>}")]
    [InlineData("{{{Name}", "{<Name>")]
    [InlineData("{Name}}}", "<Name>}")]
    [InlineData("{Name}{Min}{Max}", "<Name><Min><Max>")]
    [InlineData("{Name}{{{Field}}}{Max}", "<Name>{<Field>}<Max>")]
    public void Boundary_positions_of_braces(string template, string shown)
    {
        Assert.Equal(shown, Show(Segments(template)));
    }

    [Theory(DisplayName = "[UC-024] {Value}, a wrong case and a made-up name are unknown, whatever is allowed")]
    [InlineData("Value")]
    [InlineData("name")]
    [InlineData("FIELD")]
    [InlineData("Minimum")]
    [InlineData("Name1")]
    public void An_unknown_name_is_refused_with_its_name(string name)
    {
        var error = Refused("x {" + name + "} y");
        Assert.Equal(TemplateErrorKind.UnknownPlaceholder, error.Kind);
        Assert.Equal(name, error.Placeholder);
        Assert.Equal(2, error.Position);
    }

    [Fact(DisplayName = "[UC-024] spaces inside the braces make the placeholder unknown")]
    public void Spaces_inside_braces_are_unknown()
    {
        foreach (var spaced in new[] { " Name ", " Name", "Name ", " " })
        {
            var error = Refused("{" + spaced + "}");
            Assert.Equal(TemplateErrorKind.UnknownPlaceholder, error.Kind);
            Assert.Equal(spaced, error.Placeholder);
        }
    }

    [Fact(DisplayName = "[UC-024] a placeholder outside the allowed set is unknown, an allowed one is not")]
    public void The_allowed_set_is_a_parameter()
    {
        var required = TemplatePlaceholder.Name | TemplatePlaceholder.Field;
        Assert.Equal("<Name> is required", Show(Segments("{Name} is required", required)));
        var error = Refused("{Name} must be at least {Min}", required);
        Assert.Equal(TemplateErrorKind.UnknownPlaceholder, error.Kind);
        Assert.Equal("Min", error.Placeholder);
        Assert.Equal(24, error.Position);
    }

    [Fact(DisplayName = "[UC-024] with nothing allowed every placeholder is unknown and plain text still parses")]
    public void Nothing_allowed_refuses_every_placeholder()
    {
        foreach (var name in new[] { "Name", "Field", "Min", "Max", "Values", "Pattern" })
            Assert.Equal(TemplateErrorKind.UnknownPlaceholder,
                Refused("{" + name + "}", TemplatePlaceholder.None).Kind);
        Assert.Equal("text { and }", Show(Segments("text {{ and }}", TemplatePlaceholder.None)));
    }

    [Theory(DisplayName = "[UC-024] a format specifier is an error, even on a known name")]
    [InlineData("{Min:N0}", "Min:N0")]
    [InlineData("{Name:}", "Name:")]
    [InlineData("{:N0}", ":N0")]
    [InlineData("{Value:x}", "Value:x")]
    public void A_format_specifier_is_refused(string template, string text)
    {
        var error = Refused(template);
        Assert.Equal(TemplateErrorKind.FormatSpecifier, error.Kind);
        Assert.Equal(text, error.Placeholder);
        Assert.Equal(0, error.Position);
    }

    [Fact(DisplayName = "[UC-024] empty braces are an error")]
    public void Empty_braces_are_refused()
    {
        var error = Refused("ab {} cd");
        Assert.Equal(TemplateErrorKind.EmptyBraces, error.Kind);
        Assert.Equal(3, error.Position);
        Assert.Null(error.Placeholder);
    }

    [Theory(DisplayName = "[UC-024] a lone brace is unbalanced, at the index of the brace that cannot pair")]
    [InlineData("}", 0)]
    [InlineData("{", 0)]
    [InlineData("abc }", 4)]
    [InlineData("abc {", 4)]
    [InlineData("abc {Name", 4)]
    [InlineData("{Na{me}", 3)]
    [InlineData("{{{", 2)]
    [InlineData("}}}", 2)]
    [InlineData("{{}", 2)]
    [InlineData("{Name}}", 6)]
    [InlineData("{{Name}", 6)]
    [InlineData("{Name} {", 7)]
    public void A_lone_brace_is_unbalanced(string template, int position)
    {
        var error = Refused(template);
        Assert.Equal(TemplateErrorKind.Unbalanced, error.Kind);
        Assert.Equal(position, error.Position);
        Assert.Null(error.Placeholder);
    }

    [Fact(DisplayName = "[UC-024] the leftmost fault is the one reported")]
    public void The_first_fault_wins()
    {
        Assert.Equal(TemplateErrorKind.UnknownPlaceholder, Refused("{Value} {} {").Kind);
        Assert.Equal(TemplateErrorKind.EmptyBraces, Refused("{} {Value}").Kind);
    }

    [Fact(DisplayName = "[UC-024] a template of a thousand characters parses and resolves")]
    public void A_long_template_parses()
    {
        var plain = new string('a', 1000);
        Assert.Equal(plain, Assert.Single(Segments(plain)).Text);
        var template = new string('x', 495) + "{Name}" + new string('y', 499);
        Assert.Equal(1000, template.Length);
        Assert.Equal(new string('x', 495) + "Title" + new string('y', 499), Resolved(template, Sample()));
        var braces = string.Concat(Enumerable.Repeat("{{}}", 250));
        Assert.Equal(string.Concat(Enumerable.Repeat("{}", 250)), Assert.Single(Segments(braces)).Text);
    }

    [Fact(DisplayName = "[UC-024] Resolve writes Name, Min, Max, Values and Pattern into the text")]
    public void Resolve_folds_the_arguments()
    {
        Assert.Equal("Title: 3..10 in red, green like ^[a-z]+$",
            Resolved("{Name}: {Min}..{Max} in {Values} like {Pattern}", Sample()));
    }

    [Fact(DisplayName = "[UC-024] Resolve keeps {Field} as a segment between the text around it")]
    public void Resolve_keeps_field_symbolic()
    {
        var segments = MessageTemplate.Resolve(Segments("A {Field} of {Name} is {Field}!"), Sample());
        Assert.Equal("A <Field> of Title is <Field>!", Show(segments));
        Assert.Equal(new[] { TemplatePlaceholder.None, TemplatePlaceholder.Field, TemplatePlaceholder.None,
            TemplatePlaceholder.Field, TemplatePlaceholder.None }, segments.Select(s => s.Placeholder));
        Assert.Equal("A ", segments[0].Text);
        Assert.Equal(" of Title is ", segments[2].Text);
        Assert.Equal("!", segments[4].Text);
    }

    [Fact(DisplayName = "[UC-024] Resolve shapes: only {Field}, two together, none, and folded text that is empty")]
    public void Resolve_shapes()
    {
        Assert.Equal("<Field>", Resolved("{Field}", Sample()));
        Assert.Equal("<Field><Field>", Resolved("{Field}{Field}", Sample()));
        Assert.Equal("a<Field>b", Resolved("a{Field}{Name}{Name}b", new TemplateValues { Name = "" }));
        Assert.Equal("one text", Assert.Single(MessageTemplate.Resolve(Segments("one {Name}"),
            new TemplateValues { Name = "text" })).Text);
        Assert.Empty(MessageTemplate.Resolve(Segments("{Pattern}"), new TemplateValues { Pattern = "" }));
    }

    [Theory(DisplayName = "[UC-024] {Values} joins with a comma and a space: none, one, many")]
    [InlineData(new string[0], "")]
    [InlineData(new[] { "a" }, "a")]
    [InlineData(new[] { "a", "b", "c" }, "a, b, c")]
    public void Values_are_joined(string[] values, string text)
    {
        Assert.Equal(text, Resolved("{Values}", new TemplateValues { Values = values }));
    }

    [Theory(DisplayName = "[UC-024] a placeholder the template holds and the caller gave no value for is refused")]
    [InlineData("{Name}", "Name")]
    [InlineData("{Min}", "Min")]
    [InlineData("{Max}", "Max")]
    [InlineData("{Values}", "Values")]
    [InlineData("{Pattern}", "Pattern")]
    public void A_missing_value_is_refused(string template, string name)
    {
        var segments = Segments(template);
        var thrown = Assert.Throws<InvalidOperationException>(() => MessageTemplate.Resolve(segments, default));
        Assert.Contains("{" + name + "}", thrown.Message);
    }

    [Fact(DisplayName = "[UC-024] a value no placeholder asks for is ignored, and {Field} needs none")]
    public void Unused_values_are_ignored()
    {
        Assert.Equal("x", Resolved("x", Sample()));
        Assert.Equal("<Field>", Resolved("{Field}", default));
    }

    [Theory(DisplayName = "[UC-024] only the five argument placeholders are folded")]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(64)]
    public void Fold_refuses_what_is_not_an_argument(int placeholder)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Sample().Fold((TemplatePlaceholder)placeholder));
    }

    [Fact(DisplayName = "[UC-024] numbers are written with the invariant culture under a decimal-comma culture")]
    public void Numbers_are_culture_invariant()
    {
        UnderCommaCulture(() =>
        {
            var values = new TemplateValues { Min = 1.5, Max = 1234567.25 };
            Assert.Equal("1.5 and 1234567.25", Resolved("{Min} and {Max}", values));
            values = new TemplateValues { Min = -2.5, Max = 1234567L };
            Assert.Equal("-2.5 and 1234567", Resolved("{Min} and {Max}", values));
            values = new TemplateValues { Min = 0.1, Max = 100 };
            Assert.Equal("0.1 and 100", Resolved("{Min} and {Max}", values));
        });
    }

    [Fact(DisplayName = "[UC-024] a number keeps every digit: a long beyond 2^53 and the shortest round-trip double")]
    public void Numbers_keep_their_digits()
    {
        var values = new TemplateValues { Min = 9007199254740993L, Max = 0.30000000000000004 };
        Assert.Equal("9007199254740993 0.30000000000000004", Resolved("{Min} {Max}", values));
        values = new TemplateValues { Min = long.MinValue, Max = 5.0 };
        Assert.Equal("-9223372036854775808 5", Resolved("{Min} {Max}", values));
    }

    [Fact(DisplayName = "[SEC][UC-024] no escaping is done: quotes, backslashes, newlines and markup stay as given")]
    public void Nothing_is_escaped()
    {
        const string hostile = "a\"b\\c\nd<script>&'\u0000";
        var values = new TemplateValues { Name = hostile, Pattern = hostile, Values = new[] { hostile } };
        Assert.Equal(hostile + "|" + hostile + "|" + hostile, Resolved("{Name}|{Pattern}|{Values}", values));
        Assert.Equal("say \"hi\"\\", Resolved("say \"hi\"\\", values));
    }

    [Fact(DisplayName = "[SEC][UC-024] a value with braces is written as it is and never expanded again")]
    public void A_value_with_braces_is_never_expanded()
    {
        var values = new TemplateValues
        {
            Name = "{Name}", Min = 1, Max = 2, Values = new[] { "{Name}", "{{", "}" }, Pattern = "{Min}",
        };
        Assert.Equal("{Name}, {{, } / {Min}", Resolved("{Values} / {Pattern}", values));
        Assert.Equal("Pick {Name}, {{, } for {Name} ({Min})", Resolved("Pick {Values} for {Name} ({Pattern})", values));
        Assert.Equal("{Name}", Resolved("{Name}", values));
        Assert.Equal("{Name}", Resolved("{{Name}}", values));
        Assert.Equal("}, {{x", Resolved("{Values}x", new TemplateValues { Values = new[] { "}", "{{" } }));
    }

    [Fact(DisplayName = "[SEC][UC-024] a value that reads {Field} stays text and does not become the symbolic segment")]
    public void A_value_that_names_field_stays_text()
    {
        var values = new TemplateValues { Name = "{Field}", Pattern = "{Field}", Values = new[] { "{Field}" } };
        var segments = MessageTemplate.Resolve(Segments("{Name} {Pattern} {Values}"), values);
        var only = Assert.Single(segments);
        Assert.Equal(TemplatePlaceholder.None, only.Placeholder);
        Assert.Equal("{Field} {Field} {Field}", only.Text);
    }

    [Fact(DisplayName = "[SEC][UC-024] a template whose text resolves to a placeholder is not resolved again")]
    public void The_resolved_text_is_final()
    {
        var values = new TemplateValues { Name = "{", Pattern = "Name}" };
        var only = Assert.Single(MessageTemplate.Resolve(Segments("{Name}{Pattern}"), values));
        Assert.Equal(TemplatePlaceholder.None, only.Placeholder);
        Assert.Equal("{Name}", only.Text);
    }
}
