using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationTemplateDiagnosticTests
{
    private const string Id = "APILITE041";

    private const string Tail = " The rule is not emitted. A text holds only the placeholders its attribute takes"
        + " and is not blank, a brace written twice is a literal brace, and a Code starts with a letter and holds"
        + " letters, digits, '_', '.' and '-'.";

    private const string Header = """
        using System;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        """;

    private const string SourcePath = "/proj/Probe.cs";

    private const string Validators = "ApiLite.Validators.g.cs";

    private static GeneratorCompileHarness.Outcome Generate(string declarations, params MetadataReference[] extra)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationTemplateDiagnostic_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(Header + declarations, path: SourcePath)],
            [.. GeneratorCompileHarness.ShippedReferences(), .. extra]);
        return GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
    }

    private static MetadataReference Library(string declarations)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationTemplateLibrary", Header.Replace("namespace Probe;", "namespace Lib;") + declarations,
            GeneratorCompileHarness.ShippedReferences());
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    private static int LineOf(GeneratorCompileHarness.Outcome run, string marker) =>
        run.Output.SyntaxTrees.Single(t => t.FilePath == SourcePath).GetText().Lines
            .Single(l => l.ToString().Contains(marker, Ordinal)).LineNumber;

    private static string TextAt(GeneratorCompileHarness.Outcome run, Diagnostic diagnostic) =>
        run.Output.SyntaxTrees.Single(t => t.FilePath == SourcePath).GetText().ToString(diagnostic.Location.SourceSpan);

    private static string Body(string attribute) => $$"""
        public sealed class Body
        {
            [Required] public string Good { get; set; } = "";
            [{{attribute}}] public string Broken { get; set; } = "";
        }
        """;

    private static string Takes(string token, string names = "Name, Field") =>
        $"the placeholder '{token}' is not one this attribute takes ({names})";

    private static string Unmatched(string token) =>
        $"the code '{token}' does not match ^[A-Za-z][A-Za-z0-9_.-]*$";

    private static Diagnostic[] Reported(GeneratorCompileHarness.Outcome run) =>
        [.. run.Diagnostics.Where(d => d.Id == Id)];

    public static TheoryData<string, string> Bad() => new()
    {
        { "Required(ErrorMessage = \"{Value} is needed\")", Takes("{Value}") },
        { "Required(ErrorMessage = \"{Bogus} gone\")", Takes("{Bogus}") },
        { "Required(ErrorMessage = \"{Min} gone\")", Takes("{Min}") },
        { "Required(ErrorMessage = \"{Values} {Pattern}\")", Takes("{Values}") },
        { "Email(ErrorMessage = \"{Max} no\")", Takes("{Max}") },
        { "MinLength(4, ErrorMessage = \"{Max} no\")", Takes("{Max}", "Name, Field, Min") },
        { "MaxLength(3, ErrorMessage = \"{Min} no\")", Takes("{Min}", "Name, Field, Max") },
        { "Required(ErrorMessage = \"{name} no\")", Takes("{name}") },
        { "Required(ErrorMessage = \"{Name gone\")", "the brace '{' at position 0 has no partner" },
        { "Email(ErrorMessage = \"no} way\")", "the brace '}' at position 2 has no partner" },
        { "MinLength(4, ErrorMessage = \"{Name{\")", "the brace '{' at position 5 has no partner" },
        { "MaxLength(3, ErrorMessage = \"{{Name}\")", "the brace '}' at position 6 has no partner" },
        { "MinLength(4, ErrorMessage = \"{} no\")", "the braces at position 0 are empty" },
        { "Required(ErrorMessage = \"ok {}\")", "the braces at position 3 are empty" },
        { "MaxLength(3, ErrorMessage = \"{Name:x} no\")", "the placeholder '{Name:x}' has a format specifier" },
        { "Required(ErrorMessage = \"{0:D} no\")", "the placeholder '{0:D}' has a format specifier" },
        { "Required(ErrorMessage = \"\")", "the text is empty or only white space" },
        { "Email(ErrorMessage = \"   \")", "the text is empty or only white space" },
        { "MinLength(2, ErrorMessage = \"\\t\\n\")", "the text is empty or only white space" },
        { "Required(Code = \"\")", Unmatched("") },
        { "Email(Code = \"1st\")", Unmatched("1st") },
        { "MinLength(2, Code = \"has space\")", Unmatched("has space") },
        { "MaxLength(2, Code = \"a/b\")", Unmatched("a/b") },
        { "Required(Code = \"\\u00FCber\")", Unmatched("\u00FCber") },
        { "Required(Code = \"ok\\n\")", Unmatched("ok\\u000A") },
        { "Required(Code = \"_lead\")", Unmatched("_lead") },
    };

    [Theory(DisplayName = "a bad ErrorMessage template or Code is one Error APILITE041 naming the attribute, "
        + "the property and the token, and the rule is not emitted")]
    [MemberData(nameof(Bad))]
    public void A_bad_text_is_reported_once_and_its_rule_is_not_emitted(string attribute, string why)
    {
        var run = Generate(Body(attribute));

        var diagnostic = Assert.Single(Reported(run));
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("ApiLite", diagnostic.Descriptor.Category);
        Assert.Contains(why, diagnostic.GetMessage(), Ordinal);
        Assert.Contains("on 'Broken'", diagnostic.GetMessage(), Ordinal);
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "CS8785");
        var generated = run.Text(Validators);
        Assert.Contains("Good is required", generated, Ordinal);
        Assert.DoesNotContain("Broken", generated, Ordinal);
    }

    public static TheoryData<string, string> Whole() => new()
    {
        {
            "Required(ErrorMessage = \"{Value} is needed\")",
            "The [Required] on 'Broken' has an invalid ErrorMessage: " + Takes("{Value}") + "."
        },
        {
            "MinLength(4, ErrorMessage = \"{Name:x}\")",
            "The [MinLength] on 'Broken' has an invalid ErrorMessage: "
            + "the placeholder '{Name:x}' has a format specifier."
        },
        { "Email(Code = \"1st\")", "The [Email] on 'Broken' has an invalid Code: " + Unmatched("1st") + "." },
        {
            "MaxLength(3, ErrorMessage = \"\")",
            "The [MaxLength] on 'Broken' has an invalid ErrorMessage: the text is empty or only white space."
        },
    };

    [Theory(DisplayName = "the whole text of APILITE041 is the attribute, the property, the part, the reason, "
        + "then the fix")]
    [MemberData(nameof(Whole))]
    public void The_message_reads_in_one_order(string attribute, string head)
    {
        var diagnostic = Assert.Single(Reported(Generate(Body(attribute))));

        Assert.Equal(head + Tail, diagnostic.GetMessage());
    }

    public static TheoryData<string> Fine() => new()
    {
        { "Required(ErrorMessage = \"{Name} needs {Field}\")" },
        { "Required(ErrorMessage = \"{{Name}} is a literal\")" },
        { "Email(ErrorMessage = \"{{}} and {{ and }}\")" },
        { "Email(ErrorMessage = \"a: b {Name}\")" },
        { "MinLength(2, ErrorMessage = \"{Min} or more for {Name}\")" },
        { "MaxLength(2, ErrorMessage = \"at most {Max} for {Field}\")" },
        { "Required(ErrorMessage = \" padded \")" },
        { "Required(ErrorMessage = null)" },
        { "Required(Code = null)" },
        { "Required(Code = \"A\")" },
        { "Email(Code = \"need-name\")" },
        { "MinLength(2, Code = \"A1_.-b\")" },
        { "MaxLength(2, Code = \"too.long_1\", ErrorMessage = \"{Name} is long\")" },
    };

    [Theory(DisplayName = "a valid template, an unset ErrorMessage or Code and a valid Code are not reported "
        + "and the rule is emitted")]
    [MemberData(nameof(Fine))]
    public void A_valid_text_is_not_reported(string attribute)
    {
        var run = Generate(Body(attribute));

        Assert.Empty(run.Diagnostics);
        Assert.Contains("Validate(global::Probe.Body d)", run.Text(Validators), Ordinal);
        Assert.Contains("d.Broken", run.Text(Validators), Ordinal);
    }

    [Fact(DisplayName = "a bad rule is the only consequence: the other rules of the type and the other types "
        + "still emit")]
    public void The_other_rules_still_emit()
    {
        var run = Generate("""
            public sealed class Mixed
            {
                [Required(ErrorMessage = "{Name} is a must")] public string First { get; set; } = "";
                [Required(ErrorMessage = "{Bogus}")] public string Second { get; set; } = "";
                [MinLength(3, ErrorMessage = "{Name} is short")] public string Third { get; set; } = "";
                [Email(Code = "bad code")] public string Fourth { get; set; } = "";
            }

            public sealed class Alone
            {
                [Required(ErrorMessage = "")] public string Only { get; set; } = "";
            }

            public sealed class Healthy
            {
                [Required] public string Fine { get; set; } = "";
            }
            """);

        Assert.Equal(3, Reported(run).Length);
        var generated = run.Text(Validators);
        Assert.Contains("First is a must", generated, Ordinal);
        Assert.Contains("Third is short", generated, Ordinal);
        Assert.Contains("Fine is required", generated, Ordinal);
        Assert.DoesNotContain("Second", generated, Ordinal);
        Assert.DoesNotContain("Fourth", generated, Ordinal);
        Assert.DoesNotContain("Only", generated, Ordinal);
        Assert.DoesNotContain("Alone", generated, Ordinal);
    }

    [Fact(DisplayName = "one diagnostic per bad attribute: a template and a Code both bad give one, "
        + "two bad attributes give two")]
    public void One_diagnostic_per_attribute()
    {
        var run = Generate("""
            public sealed class Both
            {
                [Required(ErrorMessage = "{Bogus}", Code = "bad code")] public string One { get; set; } = "";
                [Required(ErrorMessage = ""), MinLength(2, Code = "9")] public string Two { get; set; } = "";
            }
            """);

        var messages = Reported(run).Select(d => d.GetMessage()).ToArray();
        Assert.Equal(3, messages.Length);
        Assert.Single(messages, m => m.StartsWith("The [Required] on 'One' has an invalid ErrorMessage:", Ordinal));
        Assert.Single(messages, m => m.StartsWith("The [Required] on 'Two' has an invalid ErrorMessage:", Ordinal));
        Assert.Single(messages, m => m.StartsWith("The [MinLength] on 'Two' has an invalid Code:", Ordinal));
    }

    [Fact(DisplayName = "the diagnostic is at the attribute: its file, its span and its line and column")]
    public void The_diagnostic_is_at_the_attribute()
    {
        var run = Generate("""
            public sealed class Placed
            {
                [Required] public string Good { get; set; } = "";

                [MinLength(2, ErrorMessage = "{Bogus}")]
                public string Broken { get; set; } = "";
            }
            """);

        var diagnostic = Assert.Single(Reported(run));
        var span = diagnostic.Location.GetLineSpan();
        var tree = run.Output.SyntaxTrees.Single(t => t.FilePath == SourcePath);
        Assert.Equal(SourcePath, span.Path);
        var text = tree.GetText().ToString(diagnostic.Location.SourceSpan);
        Assert.Equal("MinLength(2, ErrorMessage = \"{Bogus}\")", text);
        Assert.Equal(8, span.StartLinePosition.Line);
        Assert.Equal(5, span.StartLinePosition.Character);
        Assert.Equal(8, span.EndLinePosition.Line);
        Assert.Equal(43, span.EndLinePosition.Character);
    }

    [Fact(DisplayName = "an inherited bad attribute is reported once, where it is declared, "
        + "and the derived validator does not emit it")]
    public void An_inherited_bad_attribute_is_reported_where_it_is_declared()
    {
        var run = Generate("""
            public class Parent
            {
                [Required(ErrorMessage = "{Bogus}")] public virtual string Title { get; set; } = "";
                [Required] public virtual string Note { get; set; } = "";
            }

            public sealed class Child : Parent
            {
                public override string Title { get; set; } = "";
                public override string Note { get; set; } = "";
            }
            """);

        var diagnostic = Assert.Single(Reported(run));
        Assert.Contains("on 'Title'", diagnostic.GetMessage(), Ordinal);
        Assert.Equal(6, diagnostic.Location.GetLineSpan().StartLinePosition.Line);
        var generated = run.Text(Validators);
        Assert.Contains("Validate(global::Probe.Child d)", generated, Ordinal);
        Assert.Contains("Note is required", generated, Ordinal);
        Assert.DoesNotContain("Title", generated, Ordinal);
    }

    [Fact(DisplayName = "a bad attribute on a type no validator is written for (a generic type) is still reported")]
    public void A_bad_attribute_on_a_generic_type_is_reported()
    {
        var run = Generate("""
            public sealed class Payload<T>
            {
                [Required(ErrorMessage = "{Bogus}")] public string Name { get; set; } = "";
                public T? Value { get; set; }
            }
            """);

        Assert.Contains("on 'Name'", Assert.Single(Reported(run)).GetMessage(), Ordinal);
        Assert.Equal("", run.Text(Validators));
    }

    [Fact(DisplayName = "[SEC] the offending token is quoted in the message: control and line characters "
        + "are escaped and a long token is cut")]
    public void The_token_cannot_break_the_message_line()
    {
        var run = Generate("""
            public sealed class Hostile
            {
                [Required(Code = "a\r\nb\u2028c\u0000d")] public string One { get; set; } = "";
                [Required(Code = "abcdefghijklmnopqrstuvwxyz0123456789ABCDEFGHIJKLMNOP qrstuvwxyz")]
                public string Two { get; set; } = "";
                [Required(ErrorMessage = "{a\nb}")] public string Three { get; set; } = "";
                [Required(Code = "p\u2029q\uFEFFr\uD800s\uE000t\u0378u")] public string Four { get; set; } = "";
            }
            """);

        var messages = Reported(run).Select(d => d.GetMessage()).ToArray();
        Assert.Equal(4, messages.Length);
        Assert.All(messages, m => Assert.DoesNotContain(m, c => c is '\r' or '\n' or '\u2028' or '\0'));
        Assert.Contains(messages, m => m.Contains(Unmatched("a\\u000D\\u000Ab\\u2028c\\u0000d"), Ordinal));
        Assert.Contains(messages, m => m.Contains(Unmatched("abcdefghijklmnopqrstuvwxyz0123456789ABCD..."), Ordinal));
        Assert.Contains(messages, m => m.Contains(Takes("{a\\u000Ab}"), Ordinal));
        Assert.Contains(messages, m => m.Contains(
            Unmatched("p\\u2029q\\uFEFFr\\uD800s\\uE000t\\u0378u"), Ordinal));
    }

    [Fact(DisplayName = "a const text is read like a literal: a const that is a bad template is reported")]
    public void A_const_text_is_checked()
    {
        var run = Generate("""
            public static class Texts
            {
                public const string Bad = "{Bogus}";
                public const string Good = "{Name} is a must";
            }

            public sealed class Constants
            {
                [Required(ErrorMessage = Texts.Good)] public string Fine { get; set; } = "";
                [Required(ErrorMessage = Texts.Bad)] public string Broken { get; set; } = "";
                [Required(ErrorMessage = "{Name}" + "{Bogus}")] public string Joined { get; set; } = "";
            }
            """);

        var named = Reported(run).Select(d => d.GetMessage().Split('\'')[1]).OrderBy(n => n).ToArray();
        Assert.Equal(["Broken", "Joined"], named);
        Assert.Contains("Fine is a must", run.Text(Validators), Ordinal);
    }

    [Fact(DisplayName = "an attribute with no syntax reference has no place, "
        + "and the diagnostic is reported without a location")]
    public void An_attribute_with_no_syntax_is_reported_without_a_location()
    {
        var place = ValidationGenerator.Place.Of((SyntaxReference?)null);

        Assert.Equal(Location.None, place.Where());
        Assert.Equal(new ValidationGenerator.Place("", 0, 0, 0, 0, 0, 0), place);
    }

    private const string Generic = """
        public class Parent<T>
        {
            [Email(Code = "bad code")] public T Value { get; set; } = default!;
            [Required] public string Note { get; set; } = "";
        }

        """;

    [Fact(DisplayName = "a bad attribute of a generic base closed by the derived type is reported once, "
        + "at the derived type, naming the base member, and its rule is not emitted")]
    public void A_bad_attribute_of_a_closed_generic_base_is_reported_at_the_derived_type()
    {
        var run = Generate(Generic + """
            public sealed class Child : Parent<string>
            {
                [Required] public string Own { get; set; } = "";
            }
            """);

        var diagnostic = Assert.Single(Reported(run));
        Assert.StartsWith(
            "The [Email] on 'Parent<string>.Value' has an invalid Code:", diagnostic.GetMessage(), Ordinal);
        Assert.Equal("Child", TextAt(run, diagnostic));
        Assert.Equal(LineOf(run, "class Child"), diagnostic.Location.GetLineSpan().StartLinePosition.Line);
        var generated = run.Text(Validators);
        Assert.Contains("Own is required", generated, Ordinal);
        Assert.Contains("Note is required", generated, Ordinal);
        Assert.DoesNotContain("d.Value", generated, Ordinal);
    }

    private const string LibraryBase = """
        public class Parent
        {
            [Required(Code = "bad code")] public string Name { get; set; } = "";
            [Required] public string Note { get; set; } = "";
        }
        """;

    [Fact(DisplayName = "a bad attribute of a base declared in a referenced assembly is reported once, "
        + "at the derived type, and its rule is not emitted")]
    public void A_bad_attribute_of_a_referenced_base_is_reported_at_the_derived_type()
    {
        var run = Generate("""
            public sealed class Child : Lib.Parent
            {
                [Required] public string Own { get; set; } = "";
            }
            """, Library(LibraryBase));

        var diagnostic = Assert.Single(Reported(run));
        Assert.StartsWith("The [Required] on 'Parent.Name' has an invalid Code:", diagnostic.GetMessage(), Ordinal);
        Assert.Equal("Child", TextAt(run, diagnostic));
        var generated = run.Text(Validators);
        Assert.Contains("Own is required", generated, Ordinal);
        Assert.Contains("Note is required", generated, Ordinal);
        Assert.DoesNotContain("d.Name", generated, Ordinal);
    }

    [Fact(DisplayName = "the same bad base gives one error at each derived type, and a good inherited attribute "
        + "is emitted")]
    public void Each_derived_type_of_a_bad_base_has_its_own_error()
    {
        var run = Generate("""
            public class Parent<T>
            {
                [Email(Code = "bad code")] public T Value { get; set; } = default!;
                [Required(ErrorMessage = "{Name} must be set")] public string Title { get; set; } = "";
            }

            public sealed class First : Parent<string> { }

            public sealed class Second : Parent<string> { }
            """);

        var diagnostics = Reported(run);
        Assert.Equal(2, diagnostics.Length);
        Assert.Equal(["First", "Second"], diagnostics.Select(d => TextAt(run, d)).OrderBy(n => n).ToArray());
        Assert.Equal(2, diagnostics.Select(d => d.Location.GetLineSpan().StartLinePosition.Line).Distinct().Count());
        var generated = run.Text(Validators);
        Assert.Contains("Validate(global::Probe.First d)", generated, Ordinal);
        Assert.Contains("Validate(global::Probe.Second d)", generated, Ordinal);
        Assert.Contains("Title must be set", generated, Ordinal);
        Assert.DoesNotContain("d.Value", generated, Ordinal);
    }

    [Fact(DisplayName = "a bad attribute the open generic declaration reports itself is not reported again "
        + "for a type that closes it")]
    public void A_generic_base_that_reports_itself_is_not_reported_again()
    {
        var run = Generate("""
            public class Parent<T>
            {
                [Required(Code = "bad code")] public string Name { get; set; } = "";
            }

            public sealed class Child : Parent<int> { }
            """);

        var diagnostic = Assert.Single(Reported(run));
        Assert.StartsWith("The [Required] on 'Name' has an invalid Code:", diagnostic.GetMessage(), Ordinal);
        Assert.Equal("Required(Code = \"bad code\")", TextAt(run, diagnostic));
    }

    [Fact(DisplayName = "a bad attribute of a base property that the derived type overrides is reported "
        + "at the derived type when the base is a closed generic")]
    public void A_bad_attribute_behind_an_override_of_a_generic_base_is_reported()
    {
        var run = Generate("""
            public class Parent<T>
            {
                [Required(ErrorMessage = "{Bogus}")] public virtual T Title { get; set; } = default!;
            }

            public sealed class Child : Parent<string>
            {
                public override string Title { get; set; } = "";
            }
            """);

        var diagnostic = Assert.Single(Reported(run));
        Assert.Contains("on 'Parent<string>.Title'", diagnostic.GetMessage(), Ordinal);
        Assert.Equal("Child", TextAt(run, diagnostic));
        Assert.DoesNotContain("d.Title", run.Text(Validators), Ordinal);
    }

    [Fact(DisplayName = "an edit elsewhere in the file of a type with an inherited bad attribute "
        + "is a cache hit of the read step")]
    public void An_edit_after_the_type_is_a_cache_hit()
    {
        var source = Header + Generic + "public sealed class Child : Parent<string> { }\n";
        var before = GeneratorCompileHarness.Parse(source, path: SourcePath);
        var compilation = GeneratorCompileHarness.Compile(
            "TemplateCache", [before], GeneratorCompileHarness.ShippedReferences());
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new ValidationGenerator().AsSourceGenerator()],
            optionsProvider: BuildProperties.None,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, true));
        driver = driver.RunGenerators(compilation);
        Assert.Single(driver.GetRunResult().Diagnostics, d => d.Id == Id);

        var edited = GeneratorCompileHarness.Parse(source + "// a comment after the types\n", path: SourcePath);
        driver = driver.RunGenerators(compilation.ReplaceSyntaxTree(before, edited));

        var reasons = driver.GetRunResult().Results.Single().TrackedSteps[ValidationGenerator.ReadStep]
            .SelectMany(s => s.Outputs).Select(o => o.Reason).ToList();
        Assert.NotEmpty(reasons);
        Assert.All(reasons, r => Assert.True(
            r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, $"read step: {r}"));
        Assert.Single(driver.GetRunResult().Diagnostics, d => d.Id == Id);
    }

    [Fact(DisplayName = "a location that is not in source has no place")]
    public void A_location_outside_source_has_no_place()
    {
        var place = ValidationGenerator.Place.Of(Location.None);

        Assert.Equal(new ValidationGenerator.Place("", 0, 0, 0, 0, 0, 0), place);
    }
}
