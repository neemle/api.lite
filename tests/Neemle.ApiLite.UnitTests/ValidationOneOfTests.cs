using System.Reflection;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Validation;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationOneOfTests
{
    private const string SourcePath = "/proj/Probe.cs";

    private const string Usings =
        "using System;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\nnamespace Probe;\n";

    private const string Vocabularies = """
        public enum Phase { open, closed, archived }
        public enum Rank { zulu = 20, alpha = 0, mike = 10 }
        public enum Blank { }
        [Flags] public enum Bits { one = 1, two = 2, four = 4 }
        public enum Alias { medium = 1, normal = 1, high = 2 }
        public static class Words
        {
            public const string A = "a", B = "b", C = "c";
        }

        """;

    private const string Validators = "Neemle.ApiLite.Validation.GeneratedValidation";

    private const string ArgumentAdvice = "Change what the attribute is written with, or remove the attribute.";

    private const string TypeAdvice = "Give the member a type the attribute takes, or remove the attribute.";

    private static readonly string[] Pair = ["A", "B"];

    private static GeneratorCompileHarness.Outcome Generate(
        string declarations, GeneratorCompileHarness.Uncompilable? doesNotCompile = null)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationOneOf_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(Usings + Vocabularies + declarations, path: SourcePath)],
            GeneratorCompileHarness.PlatformReferences(), doesNotCompile: doesNotCompile);
        return GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
    }

    private static (Assembly Assembly, string Generated) Build(string declarations)
    {
        var outcome = Generate(declarations);
        Assert.Empty(outcome.Diagnostics);
        return (GeneratorCompileHarness.EmitAndLoad(outcome),
            GeneratorCompileHarness.Flat(outcome.Text("ApiLite.Validators.g.cs")));
    }

    private static string? Validate(Assembly assembly, string typeName, object? value)
    {
        var type = assembly.GetType("Probe." + typeName)!;
        var body = Activator.CreateInstance(type)!;
        type.GetProperty("V")!.SetValue(body, value);
        var validate = assembly.GetType(Validators)!.GetMethod("Validate", [type])!;
        return (string?)validate.Invoke(null, [body]);
    }

    private static FieldInfo[] Sets(Assembly assembly) => assembly
        .GetType(Validators)!
        .GetFields(BindingFlags.NonPublic | BindingFlags.Static)
        .OrderBy(f => f.Name, StringComparer.Ordinal)
        .ToArray();

    private static string[] Held(FieldInfo field) => (string[])field.GetValue(null)!;

    private static readonly Lazy<(Assembly Assembly, string Generated)> Inline = new(() => Build(
        """public sealed class Body { [OneOf("A", "B")] public string? V { get; set; } }"""));

    [Theory(DisplayName = "[UC-025] the emitted check agrees with ApiParamChecks.InSet on every value: "
                          + "ordinal, as sent")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("A")]
    [InlineData(" a ")]
    [InlineData("c")]
    [InlineData("a")]
    [InlineData("b")]
    [InlineData("B\t")]
    [InlineData("\r\nb\r\n")]
    [InlineData("A B")]
    [InlineData("AB")]
    public void The_emitted_check_is_InSet(string value)
    {
        var expected = ApiParamChecks.InSet(value, Pair) ? null : "V must be one of: A, B";

        Assert.Equal(expected, Validate(Inline.Value.Assembly, "Body", value));
    }

    [Fact(DisplayName = "a null value passes: [Required] is what refuses it")]
    public void A_null_value_passes()
    {
        Assert.False(ApiParamChecks.InSet(null, Pair));
        Assert.Null(Validate(Inline.Value.Assembly, "Body", null));
    }

    [Fact(DisplayName = "the set is one static readonly array field handed to ApiParamChecks.InSet: "
                        + "nothing is allocated per call")]
    public void The_set_is_a_static_readonly_field()
    {
        var field = Assert.Single(Sets(Inline.Value.Assembly));

        Assert.True(field.IsStatic);
        Assert.True(field.IsInitOnly);
        Assert.True(field.IsPrivate);
        Assert.Equal(typeof(string[]), field.FieldType);
        Assert.Equal(Pair, Held(field));
        Assert.Same(field.GetValue(null), field.GetValue(null));
        var generated = Inline.Value.Generated;
        Assert.Contains("global::Neemle.ApiLite.ApiParamChecks.InSet(d.V, OneOf0)", generated, Ordinal);
        var body = generated[generated.IndexOf("Validate(", Ordinal)..];
        Assert.DoesNotContain("new", body, Ordinal);
    }

    [Fact(DisplayName = "members of one set share its field, and another set has its own")]
    public void Equal_sets_share_one_field()
    {
        var (assembly, generated) = Build("""
            public sealed class First { [OneOf("a", "b", "c")] public string? V { get; set; } }
            public sealed class Second { [OneOf("a", "b", "c")] public string? V { get; set; } }
            public sealed class Third { [OneOf("c", "b", "a")] public string? V { get; set; } }
            """);

        var sets = Sets(assembly).Select(Held).ToArray();

        Assert.Equal(2, sets.Length);
        Assert.Equal(["a", "b", "c"], sets[0]);
        Assert.Equal(["c", "b", "a"], sets[1]);
        Assert.Equal("V must be one of: c, b, a", Validate(assembly, "Third", "d"));
        Assert.Equal("V must be one of: a, b, c", Validate(assembly, "Second", "d"));
        Assert.Contains("InSet(d.V, OneOf1)", generated, Ordinal);
    }

    [Theory(DisplayName = "[UC-025] every member of the set is accepted")]
    [InlineData("red")]
    [InlineData("green")]
    [InlineData("blue")]
    public void Every_member_is_accepted(string value)
    {
        var (assembly, _) = Build(
            """public sealed class Body { [OneOf("red", "green", "blue")] public string? V { get; set; } }""");

        Assert.Null(Validate(assembly, "Body", value));
        Assert.Equal("V must be one of: red, green, blue", Validate(assembly, "Body", value + "x"));
    }

    [Theory(DisplayName = "[UC-025] a vocabulary type is the member names of the enum, compared as InSet does")]
    [InlineData("open", true)]
    [InlineData(" CLOSED ", false)]
    [InlineData("Archived", false)]
    [InlineData("deleted", false)]
    [InlineData("0", false)]
    [InlineData("", false)]
    public void A_vocabulary_type_is_its_member_names(string value, bool accepted)
    {
        var (assembly, _) = Build(
            """public sealed class Body { [OneOf(typeof(Phase))] public string? V { get; set; } }""");

        Assert.Equal(["open", "closed", "archived"], Held(Assert.Single(Sets(assembly))));
        Assert.Equal(accepted ? null : "V must be one of: open, closed, archived", Validate(assembly, "Body", value));
    }

    [Fact(DisplayName = "the vocabulary is ordered as [ApiParam] ValuesFrom orders it: by the value of the member")]
    public void A_vocabulary_is_ordered_by_value()
    {
        var (assembly, _) = Build(
            """public sealed class Body { [OneOf(typeof(Rank))] public string? V { get; set; } }""");

        Assert.Equal("V must be one of: alpha, mike, zulu", Validate(assembly, "Body", "none"));
    }

    [Fact(DisplayName = "a null element of the set is the empty text, as [ApiParam] Values reads it")]
    public void A_null_element_is_the_empty_text()
    {
        var (assembly, _) = Build(
            """public sealed class Body { [OneOf("a", null!, "c")] public string? V { get; set; } }""");

        Assert.Equal(["a", "", "c"], Held(Assert.Single(Sets(assembly))));
    }

    private static readonly GeneratorCompileHarness.Uncompilable NotASet = new(
        "one row writes a number where a value or a type stands",
        "CS1503 Argument 1: cannot convert from 'int' to 'string'");

    [Theory(DisplayName = "[SEC][UC-025] a set with no value and a vocabulary ValuesFrom refuses is one Error, "
                          + "and no check is written")]
    [InlineData("OneOf", "a set that holds at least one value")]
    [InlineData("OneOf()", "a set that holds at least one value")]
    [InlineData("OneOf(new string[0])", "a set that holds at least one value")]
    [InlineData("OneOf((string[])null!)", "a set that holds at least one value")]
    [InlineData("OneOf((Type)null!)", "no type is named")]
    [InlineData("OneOf(typeof(Blank))", "Probe.Blank is not one")]
    [InlineData("OneOf(typeof(Bits))", "Probe.Bits is not one")]
    [InlineData("OneOf(typeof(Alias))", "Probe.Alias is not one")]
    [InlineData("OneOf(typeof(Words))", "Probe.Words is not one")]
    [InlineData("OneOf(typeof(string))", "string is not one")]
    [InlineData("OneOf(typeof(int[]))", "int[] is not one")]
    [InlineData("OneOf(1)", "no type is named")]
    public void A_set_with_no_value_is_one_error(string attribute, string reason)
    {
        var run = Generate($$"""
            public sealed class Body
            {
                [{{attribute}}] public string? V { get; set; }
                [OneOf("a", "b", "c")] public string? W { get; set; }
            }
            """, NotASet);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("APILITE042", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        var at = run.Output.SyntaxTrees.Single(t => t.FilePath == SourcePath).GetText()
            .ToString(diagnostic.Location.SourceSpan);
        Assert.Equal(attribute, at);
        Assert.Contains("[OneOf]", diagnostic.GetMessage(), Ordinal);
        Assert.Contains("'V'", diagnostic.GetMessage(), Ordinal);
        Assert.Contains(reason, diagnostic.GetMessage(), Ordinal);
        Assert.EndsWith(ArgumentAdvice, diagnostic.GetMessage(), Ordinal);
        Assert.DoesNotContain("Give the member a type", diagnostic.GetMessage(), Ordinal);
        var generated = GeneratorCompileHarness.Flat(run.Text("ApiLite.Validators.g.cs"));
        Assert.DoesNotContain("d.V", generated, Ordinal);
        Assert.Contains("InSet(d.W, OneOf0)", generated, Ordinal);
    }

    [Theory(DisplayName = "a refused bound advises a change of what is written, not of the member's type")]
    [InlineData("[Maximum(300)]", "a bound inside the range of byte")]
    [InlineData("[Minimum(9), Maximum(1)]", "bounds that leave a number to accept")]
    [InlineData("[Minimum(double.NaN)]", "a bound that is not NaN or an infinity")]
    public void A_refused_bound_advises_the_written_values(string attributes, string reason)
    {
        var type = attributes.Contains("NaN", Ordinal) ? "double" : "byte";

        var run = Generate($$"""public sealed class Body { {{attributes}} public {{type}} V { get; set; } }""");

        var message = Assert.Single(run.Diagnostics).GetMessage();
        Assert.Contains("it takes " + reason, message, Ordinal);
        Assert.EndsWith(ArgumentAdvice, message, Ordinal);
        Assert.DoesNotContain("Give the member a type", message, Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025] the validator of an inline set and a vocabulary uses no reflection and no "
            + "boxing")]
    public void The_validator_is_straight_line_code()
    {
        var (_, generated) = Build("""
            public sealed class Body
            {
                [OneOf("a", "b", "c")] public string? Inline { get; set; }
                [OneOf(typeof(Phase))] public Optional<string> Named { get; set; }
            }
            """);

        foreach (var text in new[] { "typeof(", "System.Reflection", "dynamic", "(object)" })
            Assert.DoesNotContain(text, generated, Ordinal);
        Assert.Contains("InSet(d.Named.Value", generated, Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-025] [OneOf] takes a string only: on any other member it is one Error and no rule")]
    [InlineData("int")]
    [InlineData("int?")]
    [InlineData("bool")]
    [InlineData("Phase")]
    [InlineData("Guid")]
    [InlineData("object")]
    [InlineData("string[]")]
    [InlineData("Optional<int>")]
    [InlineData("Clearable<int>")]
    public void A_member_that_is_no_string_is_refused(string type)
    {
        var run = Generate($$"""public sealed class Body { [OneOf("a", "b", "c")] public {{type}} V { get; set; } }""");

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("APILITE042", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains("it takes string", diagnostic.GetMessage(), Ordinal);
        Assert.EndsWith(TypeAdvice, diagnostic.GetMessage(), Ordinal);
        Assert.Equal("", run.Text("ApiLite.Validators.g.cs"));
    }

    [Theory(DisplayName = "[UC-025] on an Optional<string> an absent and a null value skip the rule, "
                          + "a present one is checked")]
    [InlineData(false, null, true)]
    [InlineData(true, null, true)]
    [InlineData(true, " B ", false)]
    [InlineData(true, "B", true)]
    [InlineData(true, "d", false)]
    [InlineData(true, "", false)]
    public void An_optional_string_is_checked_when_present(bool present, string? value, bool accepted)
    {
        var (assembly, generated) = Build(
            """public sealed class Body { [OneOf("A", "B", "C")] public Optional<string> V { get; set; } }""");

        var held = present ? Optional<string>.Of(value) : Optional<string>.Absent;

        Assert.Equal(accepted ? null : "V must be one of: A, B, C", Validate(assembly, "Body", held));
        Assert.Contains("d.V.IsPresent", generated, Ordinal);
    }

    private static readonly string[] Braces = ["{Name}", "{{", "}"];

    [Theory(DisplayName = "[SEC][UC-025] a value that looks like a placeholder is rendered as it is and never "
              + "expanded again")]
    [InlineData("", "V must be one of: {Name}, {{, }")]
    [InlineData(", ErrorMessage = \"{Name}|{Values}|{Field}\"", "V|{Name}, {{, }|v")]
    [InlineData(", ErrorMessage = \"{{{Values}}}\"", "{{Name}, {{, }}")]
    public void Values_are_rendered_literally(string named, string expected)
    {
        var (assembly, _) = Build(
            $$$"""
            public sealed class Body
            {
                [OneOf(new[] { "{Name}", "{{", "}" }{{{named}}})] public string? V { get; set; }
            }
            """);

        Assert.Equal(expected, Validate(assembly, "Body", "other"));
        Assert.Equal(Braces, Held(Assert.Single(Sets(assembly))));
        foreach (var value in Braces) Assert.Null(Validate(assembly, "Body", value));
    }

    [Fact(DisplayName = "[SEC][UC-025] quotes, backslashes, line breaks and a lone surrogate survive the emitted "
            + "literals")]
    public void Hostile_values_survive_the_literals()
    {
        var (assembly, _) = Build(
            """
            public sealed class Body
            {
                [OneOf("a\"b", "c\\d", "e\r\n\u2028f", "\uD800")] public string? V { get; set; }
            }
            """);

        string[] declared = ["a\"b", "c\\d", "e\r\n\u2028f", "\uD800"];
        Assert.Equal(declared, Held(Assert.Single(Sets(assembly))));
        Assert.Equal("V must be one of: " + string.Join(", ", declared), Validate(assembly, "Body", "x"));
    }

    [Fact(DisplayName = "a custom code is the rule's code, and the default code is oneOf")]
    public void The_rule_carries_its_code()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationOneOfRead",
            Usings + """
            public sealed class Body
            {
                [OneOf("a", "b", "c")] public string? A { get; set; }
                [OneOf("a", "b", "c", Code = "color", ErrorMessage = "no")] public Optional<string> B { get; set; }
            }
            """,
            GeneratorCompileHarness.PlatformReferences());
        var body = compilation.GetTypeByMetadataName("Probe.Body")!;

        var rules = body.GetMembers().OfType<IPropertySymbol>()
            .SelectMany(p => ValidationRules.Read(p, true)).ToArray();

        Assert.Equal(["oneOf", "color"], rules.Select(r => r.Code));
        Assert.Equal(["{Name} must be one of: {Values}", "no"], rules.Select(r => r.Template));
        Assert.Equal([ValidationPresence.Plain, ValidationPresence.OptionalInner], rules.Select(r => r.Presence));
        Assert.All(rules, rule => Assert.Equal(["a", "b", "c"], rule.Args));
    }

    [Fact(DisplayName = "[UC-025] a set on a base member and another on its override are both checked")]
    public void An_override_adds_its_own_set()
    {
        var (assembly, _) = Build("""
            public class Base { [OneOf("a", "b", "c")] public virtual string? V { get; set; } }
            public sealed class Body : Base { [OneOf("b", "c", "d")] public override string? V { get; set; } }
            """);

        Assert.Null(Validate(assembly, "Body", "b"));
        Assert.Equal("V must be one of: b, c, d", Validate(assembly, "Body", "a"));
        Assert.Equal("V must be one of: a, b, c", Validate(assembly, "Body", "d"));
    }

    [Theory(DisplayName = "a placeholder [OneOf] does not take is APILITE041")]
    [InlineData("{Min}")]
    [InlineData("{Max}")]
    [InlineData("{Pattern}")]
    public void A_placeholder_of_another_kind_is_refused(string placeholder)
    {
        var run = Generate(
            $$"""
            public sealed class Body
            {
                [OneOf("a", "b", "c", ErrorMessage = "{{placeholder}}")] public string? V { get; set; }
            }
            """);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("APILITE041", diagnostic.Id);
        Assert.Contains(placeholder, diagnostic.GetMessage(), Ordinal);
    }

    [Fact(DisplayName = "[UC-028] [OneOf] on an action parameter is APILITE006: the registry names it")]
    public void An_action_parameter_is_APILITE006()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationOneOfParameter",
            Usings + """
            [ApiController("things")]
            public sealed class ThingsController
            {
                [Get("one")]
                public System.Threading.Tasks.Task<Outcome<string>> Read([OneOf("a", "b", "c")] string? q) =>
                    System.Threading.Tasks.Task.FromResult(Outcome<string>.Ok("x"));
            }
            """,
            GeneratorCompileHarness.PlatformReferences());

        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator(), new ValidationGenerator());

        Assert.Equal("APILITE006", Assert.Single(run.Diagnostics).Id);
    }

    [Fact(DisplayName = "the registry row of [OneOf]: name, token, code, template, strictness, placeholders and "
            + "keyword")]
    public void The_registry_row()
    {
        var row = ValidationKinds.OneOf;

        Assert.Contains(row, ValidationKinds.All);
        Assert.Equal(
            ("Neemle.ApiLite.Validation.OneOfAttribute", "oneOf", "oneOf", "{Name} must be one of: {Values}", true),
            (row.MetadataName, row.Kind, row.Code, row.Template, row.Strict));
        Assert.Equal(TemplatePlaceholder.Name | TemplatePlaceholder.Field | TemplatePlaceholder.Values, row.Allowed);
        Assert.Equal("enum", row.SchemaKeyword);
        Assert.Equal("string", row.AcceptedTypes);
        Assert.Null(row.ExclusiveTemplate);
        Assert.Null(row.ExclusiveSchemaKeyword);
        Assert.True(row.SeesInner);
    }

    [Fact(DisplayName = "[OneOf] is a public attribute on a property or a parameter, with a set and a vocabulary "
            + "constructor")]
    public void The_attribute_surface()
    {
        var type = typeof(OneOfAttribute);
        var usage = type.GetCustomAttribute<AttributeUsageAttribute>()!;

        Assert.Equal(AttributeTargets.Property | AttributeTargets.Parameter, usage.ValidOn);
        Assert.False(usage.AllowMultiple);
        Assert.True(type.IsSealed);
        Assert.Equal(
            [typeof(string[]), typeof(Type)],
            type.GetConstructors().Select(c => Assert.Single(c.GetParameters()).ParameterType).OrderBy(t => t.Name));
        var set = new OneOfAttribute("a", "b", "c") { ErrorMessage = "no", Code = "color" };
        Assert.Equal(("no", "color"), (set.ErrorMessage, set.Code));
        var vocabulary = new OneOfAttribute(typeof(DayOfWeek));
        Assert.Null(vocabulary.ErrorMessage);
        Assert.Null(vocabulary.Code);
    }
}
