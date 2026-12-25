using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Validation;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationPatternTests
{
    private const string Usings =
        "using System;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\nnamespace Probe;\n";

    private const string Validators = "Neemle.ApiLite.Validation.GeneratedValidation";

    private const string Format = "V is not in the expected format";

    private const string NewRegex = "new global::System.Text.RegularExpressions.Regex(";

    private const string Options = "global::System.Text.RegularExpressions.RegexOptions.";

    private static GeneratorCompileHarness.Outcome Generate(
        string declarations, params IIncrementalGenerator[] generators)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationPattern_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(Usings + declarations, path: "/proj/Probe.cs")],
            GeneratorCompileHarness.PlatformReferences());
        return GeneratorCompileHarness.Run(
            compilation, generators.Length == 0 ? [new ValidationGenerator()] : generators);
    }

    private static (Assembly Assembly, string Generated) Build(string declarations)
    {
        var outcome = Generate(declarations);
        Assert.Empty(outcome.Diagnostics);
        return (GeneratorCompileHarness.EmitAndLoad(outcome),
            GeneratorCompileHarness.Flat(outcome.Text("ApiLite.Validators.g.cs")));
    }

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

    private static (Assembly Assembly, string Generated) One(string pattern, string arguments = "") => Build(
        $"public sealed class Body {{ [Pattern({Literal(pattern)}{arguments})] public string? V {{ get; set; }} }}");

    private static string? Validate(Assembly assembly, string typeName, params (string Name, object? Value)[] values)
    {
        var type = assembly.GetType("Probe." + typeName)!;
        var body = Activator.CreateInstance(type)!;
        foreach (var (name, value) in values) type.GetProperty(name)!.SetValue(body, value);
        var validate = assembly.GetType(Validators)!.GetMethod("Validate", [type])!;
        return (string?)validate.Invoke(null, [body]);
    }

    private static string? Check(Assembly assembly, string? value) => Validate(assembly, "Body", ("V", value));

    private static FieldInfo[] Fields(Assembly assembly) => assembly.GetType(Validators)!
        .GetNestedTypes(BindingFlags.NonPublic)
        .OrderBy(t => t.Name, StringComparer.Ordinal)
        .Select(t => Assert.Single(t.GetFields(BindingFlags.NonPublic | BindingFlags.Static)))
        .ToArray();

    private static Regex Held(FieldInfo field) => (Regex)field.GetValue(null)!;

    [Fact(DisplayName = "[UC-025] the registry row of [Pattern]")]
    public void The_registry_row()
    {
        var row = ValidationKinds.Pattern;

        Assert.Contains(row, ValidationKinds.All);
        Assert.Equal(
            ("Neemle.ApiLite.Validation.PatternAttribute", "pattern", "pattern",
                "{Name} is not in the expected format", true),
            (row.MetadataName, row.Kind, row.Code, row.Template, row.Strict));
        Assert.Equal(
            TemplatePlaceholder.Name | TemplatePlaceholder.Field | TemplatePlaceholder.Pattern, row.Allowed);
        Assert.Equal(("string", "pattern", "approximate"),
            (row.AcceptedTypes, row.SchemaKeyword, row.SchemaFidelity));
        Assert.True(row.SeesInner);
    }

    [Fact(DisplayName = "[UC-025] the attribute goes on a property or a parameter and names its text and its code")]
    public void The_attribute_surface()
    {
        var usage = typeof(PatternAttribute).GetCustomAttribute<AttributeUsageAttribute>()!;
        var attribute = new PatternAttribute("a") { ErrorMessage = "m", Code = "c" };

        Assert.Equal(AttributeTargets.Property | AttributeTargets.Parameter, usage.ValidOn);
        Assert.Equal(("m", "c"), (attribute.ErrorMessage, attribute.Code));
        var constructor = Assert.Single(typeof(PatternAttribute).GetConstructors());
        Assert.Equal("regex", Assert.Single(constructor.GetParameters()).Name);
    }

    [Fact(DisplayName = "[UC-025] the field is a static readonly Regex in a private holder class of its own")]
    public void The_field_is_held_by_its_own_class()
    {
        var (assembly, _) = One("^a+$");

        var holder = Assert.Single(assembly.GetType(Validators)!.GetNestedTypes(BindingFlags.NonPublic));
        var field = Assert.Single(Fields(assembly));

        Assert.True(holder.IsNestedPrivate);
        Assert.True(field.IsStatic);
        Assert.True(field.IsInitOnly);
        Assert.Equal(typeof(Regex), field.FieldType);
        Assert.Equal("^a+$", Held(field).ToString());
        Assert.Same(field.GetValue(null), field.GetValue(null));
    }

    [Fact(DisplayName = "[UC-025] two properties with one pattern share a field, another pattern has its own")]
    public void One_field_for_each_distinct_pattern()
    {
        var (assembly, generated) = Build("""
            public sealed class First
            {
                [Pattern("^a+$")] public string? V { get; set; }
                [Pattern("^a+$")] public string? Again { get; set; }
                [Pattern("^b+$")] public string? Other { get; set; }
            }
            public sealed class Second { [Pattern("^a+$")] public string? V { get; set; } }
            """);

        Assert.Equal(["^a+$", "^b+$"], Fields(assembly).Select(f => Held(f).ToString()).ToArray());
        Assert.Equal(2, generated.Split(NewRegex).Length - 1);
        Assert.Contains("IsMatch(Pattern0.Value, d.Again)", generated, Ordinal);
        Assert.Contains("IsMatch(Pattern1.Value, d.Other)", generated, Ordinal);
        Assert.Equal("Again is not in the expected format",
            Validate(assembly, "First", ("V", "a"), ("Again", "b"), ("Other", "b")));
    }

    [Fact(DisplayName = "[SEC][UC-025] the emitted check calls the helper, builds no Regex per call, uses no "
        + "reflection, and its field is built with NonBacktracking and the timeout")]
    public void The_emitted_text()
    {
        var generated = One("^a+$").Generated.Replace("( ", "(");
        var body = generated[generated.IndexOf("Validate(", Ordinal)..];

        Assert.Contains(
            "if (d.V is { } && !global::Neemle.ApiLite.ValidationPattern.IsMatch(Pattern0.Value, d.V))",
            body, Ordinal);
        Assert.DoesNotContain("new", body, Ordinal);
        Assert.Contains(
            NewRegex + "\"^a+$\", " + Options + "CultureInvariant | " + Options + "NonBacktracking, "
            + "global::System.TimeSpan.FromMilliseconds(250))", generated, Ordinal);
        Assert.DoesNotContain("Reflection", generated, Ordinal);
        Assert.DoesNotContain("typeof(", generated, Ordinal);
        Assert.DoesNotContain("GetType", generated, Ordinal);
        Assert.DoesNotContain("dynamic", generated, Ordinal);
        Assert.DoesNotContain("GeneratedRegex", generated, Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025] the emitted field has the options and the timeout of the build check")]
    public void The_field_uses_the_constants_of_the_check()
    {
        var (assembly, generated) = One("^a+$");
        var regex = Held(Assert.Single(Fields(assembly)));

        Assert.Equal(PatternCheck.Options, regex.Options);
        Assert.Equal(PatternCheck.Timeout, regex.MatchTimeout);
        Assert.Equal(RegexOptions.NonBacktracking | RegexOptions.CultureInvariant, PatternCheck.Options);
        Assert.Equal(TimeSpan.FromMilliseconds(250), PatternCheck.Timeout);
        Assert.Contains($"FromMilliseconds({PatternCheck.TimeoutMilliseconds})", generated, Ordinal);
    }

    [Theory(DisplayName = "[UC-025] a matching value passes and another is refused with the default text")]
    [InlineData("aaa", null)]
    [InlineData("aab", Format)]
    [InlineData(" ", Format)]
    public void The_default_text(string value, string? expected) =>
        Assert.Equal(expected, Check(One("^a+$").Assembly, value));

    [Fact(DisplayName = "[UC-025] a null value passes: [Required] is what refuses it")]
    public void A_null_value_passes() => Assert.Null(Check(One("^a+$").Assembly, null));

    [Fact(DisplayName = "[UC-025] the empty string is tested by [Pattern] like any other value")]
    public void The_empty_string_is_tested()
    {
        Assert.Equal(Format, Check(One("^a+$").Assembly, ""));
        Assert.Null(Check(One("^a*$").Assembly, ""));
    }

    [Fact(DisplayName = "[UC-025] a custom text takes {Name}, {Field} and {Pattern}, and a value is expanded once")]
    public void A_custom_text()
    {
        var (assembly, _) = One("^x{2}\\{Name\\}$", ", ErrorMessage = \"{Name}|{Field}|{Pattern}|{{}}\"");

        Assert.Equal("V|v|^x{2}\\{Name\\}$|{}", Check(assembly, "y"));
    }

    [Fact(DisplayName = "[SEC][UC-025] a pattern with a quote, a backslash and a line break is written as itself")]
    public void A_hostile_pattern_is_a_literal()
    {
        const string pattern = "^\"\\d\n\u2028\";$";
        var (assembly, _) = One(pattern);

        Assert.Equal(pattern, Held(Assert.Single(Fields(assembly))).ToString());
        Assert.Null(Check(assembly, "\"7\n\u2028\";"));
        Assert.Equal(Format, Check(assembly, "\"7\";"));
    }

    [Fact(DisplayName = "[UC-025] the code is pattern unless the attribute names one")]
    public void The_code()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationPatternCode",
            Usings + """
                public sealed class Body
                {
                    [Pattern("a")] public string? Plain { get; set; }
                    [Pattern("a", Code = "sku.format")] public string? Named { get; set; }
                }
                """,
            GeneratorCompileHarness.PlatformReferences());
        var body = compilation.GetTypeByMetadataName("Probe.Body")!;
        string CodeOf(string name) => Assert.Single(
            ValidationRules.Read(body.GetMembers(name).OfType<IPropertySymbol>().Single(), true)).Code;

        Assert.Equal(("pattern", "sku.format"), (CodeOf("Plain"), CodeOf("Named")));
    }

    [Fact(DisplayName = "[UC-025] on an Optional<string> the value is tested only when the member holds one")]
    public void An_optional_string()
    {
        var (assembly, _) = Build(
            """public sealed class Body { [Pattern("^a+$")] public Optional<string> V { get; set; } }""");
        string? Set(Optional<string> value) => Validate(assembly, "Body", ("V", value));

        Assert.Null(Set(default));
        Assert.Null(Set(Optional<string>.Of(null)));
        Assert.Equal(Format, Set(Optional<string>.Of("")));
        Assert.Null(Set(Optional<string>.Of("aa")));
        Assert.Equal(Format, Set(Optional<string>.Of("b")));
    }

    [Theory(DisplayName = "[SEC][UC-025] the match is .NET IsMatch as written: no anchors are added, $ is also before "
        + "a final line feed, and . counts UTF-16 units")]
    [InlineData("b", "abc", true)]
    [InlineData("^abc$", "abc", true)]
    [InlineData("^abc$", "abc\n", true)]
    [InlineData("\\Aabc\\z", "abc", true)]
    [InlineData("\\Aabc\\z", "abc\n", false)]
    [InlineData("^a.c$", "a\0c", true)]
    [InlineData("^.$", "\U0001F600", false)]
    [InlineData("^..$", "\U0001F600", true)]
    public void Characters_and_anchors(string pattern, string value, bool accepted) =>
        Assert.Equal(accepted ? null : Format, Check(One(pattern).Assembly, value));

    [Fact(DisplayName = "[SEC][UC-025] a lone surrogate is refused or accepted like any unit, without an exception")]
    public void A_lone_surrogate()
    {
        var lone = new string((char)0xD800, 1);

        Assert.Equal(Format, Check(One("^a+$").Assembly, lone));
        Assert.Null(Check(One("^.$").Assembly, lone));
    }

    private static T In<T>(CultureInfo culture, Func<T> read)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try
        {
            return read();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private sealed class NamedCulture(string name) : CultureInfo("")
    {
        public override string Name => name;
    }

    private static string Row(Func<string, bool> matches) =>
        string.Join(",", new[] { "i", "I", "\u0131", "\u0130" }.Select(matches));

    [Fact(DisplayName = "[SEC][UC-025] the request's culture does not change what an ignore-case pattern matches")]
    public void The_culture_does_not_change_the_match()
    {
        var turkish = new NamedCulture("tr-TR");
        string Emitted(CultureInfo culture) => In(culture, () =>
        {
            var assembly = One("(?i)^i+$").Assembly;
            return Row(value => Check(assembly, value) is null);
        });
        var sensitive = In(turkish, () => Row(new Regex("(?i)^i+$", RegexOptions.NonBacktracking).IsMatch));

        var invariant = Emitted(CultureInfo.InvariantCulture);

        Assert.Equal("True,True,False,False", invariant);
        Assert.Equal(invariant, Emitted(turkish));
        Assert.NotEqual(invariant, sensitive);
    }

    [Theory(DisplayName = "[SEC][UC-025] [Pattern] on a parameter of an action or a tool is APILITE006")]
    [InlineData("[ApiController(\"p\")]", "[Get(\"v\")]")]
    [InlineData("", "[McpTool(\"p.set\")]")]
    public void A_parameter_of_an_action_is_reported(string onClass, string onMethod)
    {
        var run = Generate(
            $"{onClass} public sealed class Tools {{ {onMethod} public System.Threading.Tasks.Task<Outcome<string>> "
            + "Set([Pattern(\"a\")] string q) => null!; }",
            new ApiGenerator(), new ValidationGenerator());

        var diagnostic = Assert.Single(run.Diagnostics, d => d.Id == "APILITE006");
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.StartsWith("Parameter 'q' of action 'Set'", diagnostic.GetMessage(), Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025] [Pattern] on a primary-constructor parameter is APILITE049")]
    public void A_constructor_parameter_is_reported()
    {
        var run = Generate("public record Body([Pattern(\"a\")] string V);");

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("APILITE049", diagnostic.Id);
        Assert.Contains("write [property: Pattern(...)]", diagnostic.GetMessage(), Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [Pattern] on a member that is not a string is APILITE042 and writes no field")]
    public void A_member_of_another_type()
    {
        var run = Generate("""public sealed class Body { [Pattern("^1$")] public int V { get; set; } }""");

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("APILITE042", diagnostic.Id);
        Assert.Contains("it takes string", diagnostic.GetMessage(), Ordinal);
        Assert.Equal("", run.Text("ApiLite.Validators.g.cs"));
    }
}
