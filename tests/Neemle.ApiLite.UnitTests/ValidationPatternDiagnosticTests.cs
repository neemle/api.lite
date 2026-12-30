using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationPatternDiagnosticTests
{
    private const string Id = "APILITE043";

    private const string SourcePath = "/proj/Probe.cs";

    private const string Usings = "using Neemle.ApiLite.Validation;\nnamespace Probe;\n";

    private const string Validators = "ApiLite.Validators.g.cs";

    private const string NewRegex = "new global::System.Text.RegularExpressions.Regex(";

    private const RegexOptions Engine = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    private static GeneratorCompileHarness.Outcome Generate(
        string declarations, GeneratorCompileHarness.Uncompilable? doesNotCompile = null)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationPatternDiagnostic_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(Usings + declarations, path: SourcePath)],
            GeneratorCompileHarness.PlatformReferences(), doesNotCompile: doesNotCompile);
        return GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
    }

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

    private static string Body(string argument) =>
        $"public sealed class Body {{ [Pattern({argument})] public string? V {{ get; set; }} }}";

    private static string Start(string member) =>
        $"The [Pattern] on '{member}' holds a pattern the validator cannot use (";

    private static void AssertRefused(string argument, string reason)
    {
        var run = Generate(Body(argument));

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(Id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.StartsWith(Start("V") + reason + "). The rule is not emitted.", diagnostic.GetMessage(), Ordinal);
        Assert.Equal("", run.Text(Validators));
    }

    [Theory(DisplayName = "[UC-028] a pattern the engine builds is silent and writes its field")]
    [InlineData("^[A-Z]{3}$")]
    [InlineData("^a+?b*?$")]
    [InlineData("(?i)^i+$")]
    [InlineData("^\\p{L}{1,100}$")]
    [InlineData("\\ba\\b")]
    [InlineData("^.{0,1000}$")]
    [InlineData("  ")]
    public void A_valid_pattern_is_silent(string pattern)
    {
        var run = Generate(Body(Literal(pattern)));

        Assert.Empty(run.Diagnostics);
        Assert.Contains(NewRegex, run.Text(Validators), Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-028] a pattern the engine refuses is an error with the engine's reason, and no "
        + "static Regex with it is written")]
    [InlineData("(a)\\1")]
    [InlineData("(?<n>a)\\k<n>")]
    [InlineData("(?=a)")]
    [InlineData("(?!a)")]
    [InlineData("(?<=a)")]
    [InlineData("(?<!a)")]
    [InlineData("(?>a)")]
    [InlineData("(a)(?(1)b|c)")]
    [InlineData("(?<x>a)(?<-x>b)")]
    [InlineData("\\Ga")]
    [InlineData("(?r)a")]
    [InlineData("[")]
    [InlineData("(a")]
    [InlineData("a)")]
    [InlineData("^.{0,5000}$")]
    [InlineData("(a{100}){100}")]
    [InlineData("^\\d{10000}$")]
    public void A_refused_pattern(string pattern)
    {
        var engine = Record.Exception(() => new Regex(pattern, Engine));

        Assert.True(engine is ArgumentException or NotSupportedException, $"the engine built {pattern}");
        AssertRefused(Literal(pattern), engine.Message);
    }

    [Fact(DisplayName = "[SEC][UC-028] a backreference passes plain syntax parsing and is refused here")]
    public void A_backreference_is_refused_by_the_engine_not_the_parser()
    {
        Assert.Null(Record.Exception(() => new Regex("(a)\\1")));

        var diagnostic = Assert.Single(Generate(Body(Literal("(a)\\1"))).Diagnostics);

        Assert.Contains("backreference", diagnostic.GetMessage(), Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-028] an empty or a null pattern is 'pattern is empty' and writes no rule")]
    [InlineData("\"\"")]
    [InlineData("null!")]
    public void An_empty_pattern(string argument) => AssertRefused(argument, "pattern is empty");

    private static readonly GeneratorCompileHarness.Uncompilable Unbound = new(
        "every row writes [Pattern] so that the compiler refuses it",
        "CS0103 The name 'Missing' does not exist",
        "CS1503 Argument 1: cannot convert from 'string[]' to 'string'",
        "CS7036 There is no argument given that corresponds to the required parameter 'regex' of 'PatternAttribute.");

    [Theory(DisplayName = "[SEC][UC-028] an attribute that does not compile writes no rule and does not stop the "
        + "generator")]
    [InlineData("[Pattern]")]
    [InlineData("[Pattern(new[] { \"a\" })]")]
    [InlineData("[Pattern(Missing)]")]
    public void An_attribute_that_does_not_compile(string attribute)
    {
        var run = Generate($"public sealed class Body {{ {attribute} public string? V {{ get; set; }} }}", Unbound);

        Assert.Equal(Id, Assert.Single(run.Diagnostics).Id);
        Assert.Equal("", run.Text(Validators));
    }

    [Fact(DisplayName = "[SEC][UC-028] a pattern of 1000 characters is taken")]
    public void A_thousand_characters_are_taken() =>
        Assert.Empty(Generate(Body(Literal(new string('a', 1000)))).Diagnostics);

    [Theory(DisplayName = "[SEC][UC-028] a pattern over 1000 characters is refused")]
    [InlineData(1001)]
    [InlineData(5000)]
    public void A_longer_pattern_is_refused(int length) =>
        AssertRefused(Literal(new string('a', length)), "pattern is longer than 1000 characters");

    [Fact(DisplayName = "[SEC][UC-028] a valid pattern beside a refused one is still checked")]
    public void A_valid_pattern_on_the_same_type_still_emits()
    {
        var run = Generate("""
            public sealed class Body
            {
                [Pattern("(?=a)")] public string? Bad { get; set; }
                [Pattern("^b+$")] public string? Good { get; set; }
            }
            """);

        Assert.StartsWith(Start("Bad"), Assert.Single(run.Diagnostics).GetMessage(), Ordinal);
        var generated = run.Text(Validators);
        Assert.Equal(1, generated.Split(NewRegex).Length - 1);
        Assert.DoesNotContain("(?=a)", generated, Ordinal);
        Assert.DoesNotContain("d.Bad", generated, Ordinal);

        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        var type = assembly.GetType("Probe.Body")!;
        var body = Activator.CreateInstance(type)!;
        type.GetProperty("Bad")!.SetValue(body, "zzz");
        type.GetProperty("Good")!.SetValue(body, "c");
        var validate = assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!
            .GetMethod("Validate", BindingFlags.Public | BindingFlags.Static, [type])!;

        Assert.Equal("Good is not in the expected format", validate.Invoke(null, [body]));
    }

    [Fact(DisplayName = "[UC-028] the error is at the attribute")]
    public void The_error_is_at_the_attribute()
    {
        var run = Generate("""
            public sealed class Body
            {
                [Pattern("(?=a)")]
                public string? V { get; set; }
            }
            """);

        var location = Assert.Single(run.Diagnostics).Location;

        Assert.Equal(SourcePath, location.GetLineSpan().Path);
        var tree = run.Output.SyntaxTrees.Single(t => t.FilePath == SourcePath);
        Assert.Equal("Pattern(\"(?=a)\")", tree.GetText().ToString(location.SourceSpan));
        Assert.Equal(4, location.GetLineSpan().StartLinePosition.Line);
    }

    private static string Generic(string pattern, string type) =>
        $"public class Box<T> {{ [Pattern(\"{pattern}\")] public {type}? V {{ get; set; }} }}\n";

    private static void AssertAtTheAttribute(GeneratorCompileHarness.Outcome run, Diagnostic diagnostic)
    {
        Assert.Equal(Id, diagnostic.Id);
        var tree = run.Output.SyntaxTrees.Single(t => t.FilePath == SourcePath);
        Assert.Equal("Pattern(\"(?=a)\")", tree.GetText().ToString(diagnostic.Location.SourceSpan));
    }

    [Theory(DisplayName = "[SEC][UC-028] a refused pattern on a member that holds a type parameter is one error at the "
        + "attribute, also when nothing closes the type")]
    [InlineData("T")]
    [InlineData("T[]")]
    [InlineData("System.Collections.Generic.List<T>")]
    public void A_refused_pattern_on_a_type_parameter(string type)
    {
        var run = Generate(Generic("(?=a)", type));

        AssertAtTheAttribute(run, Assert.Single(run.Diagnostics));
    }

    [Theory(DisplayName = "[UC-028] a usable pattern on a member that holds a type parameter is silent")]
    [InlineData("T")]
    [InlineData("T[]")]
    [InlineData("System.Collections.Generic.List<T>")]
    public void A_usable_pattern_on_a_type_parameter(string type) =>
        Assert.Empty(Generate(Generic("^a+$", type)).Diagnostics);

    [Fact(DisplayName = "[SEC][UC-028] a refused pattern in a class nested in a generic class is one error")]
    public void A_refused_pattern_nested_in_a_generic_class()
    {
        var run = Generate("""
            public static class Outer<T>
            {
                public sealed class Inner { [Pattern("(?=a)")] public T? V { get; set; } }
            }
            """);

        AssertAtTheAttribute(run, Assert.Single(run.Diagnostics));
    }

    [Fact(DisplayName = "[SEC][UC-028] a class that closes the type at string adds no second error")]
    public void A_type_closed_at_string_adds_no_error()
    {
        var run = Generate(Generic("(?=a)", "T") + "public sealed class C : Box<string> { }");

        AssertAtTheAttribute(run, Assert.Single(run.Diagnostics));
    }

    [Fact(DisplayName = "[SEC][UC-028] a class that closes the type at int adds the type gate's error only")]
    public void A_type_closed_at_int_adds_the_type_gate()
    {
        var run = Generate(Generic("(?=a)", "T") + "public sealed class D : Box<int> { }");

        var diagnostics = run.Diagnostics.OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();
        Assert.Equal(["APILITE042", Id], diagnostics.Select(d => d.Id));
        AssertAtTheAttribute(run, diagnostics[1]);
    }

    [Fact(DisplayName = "[UC-025] [MaxLength] written above [Pattern] answers a longer value with its own message")]
    public void The_rule_written_first_answers()
    {
        var run = Generate("""
            public sealed class Body
            {
                [MaxLength(3)]
                [Pattern("^a+$")]
                public string? V { get; set; }
            }
            """);

        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        var type = assembly.GetType("Probe.Body")!;
        var body = Activator.CreateInstance(type)!;
        type.GetProperty("V")!.SetValue(body, "bbbbbb");
        var validate = assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!
            .GetMethod("Validate", BindingFlags.Public | BindingFlags.Static, [type])!;

        Assert.Equal("V must be at most 3 characters", validate.Invoke(null, [body]));
    }

    [Fact(DisplayName = "[UC-028] a refused pattern on a base class is reported once, where it is written")]
    public void A_base_class_pattern_is_reported_once()
    {
        var run = Generate("""
            public class Root { [Pattern("(?=a)")] public string? V { get; set; } }
            public sealed class One : Root { }
            public sealed class Two : Root { }
            """);

        Assert.StartsWith(Start("V"), Assert.Single(run.Diagnostics).GetMessage(), Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-028] a compiler host without the engine fails closed: every pattern is refused "
        + "and there is no syntax-only fallback")]
    [InlineData("(?=a)", false)]
    [InlineData("^a$", false)]
    [InlineData("(?=a)", true)]
    [InlineData("^a$", true)]
    public void A_host_without_the_engine(string pattern, bool outOfRange)
    {
        Exception thrown = outOfRange
            ? new ArgumentOutOfRangeException("options", "no engine")
            : new PlatformNotSupportedException("no engine");

        var built = PatternCheck.TryBuild(pattern, (_, _, _) => throw thrown, out var reason);

        Assert.False(built);
        Assert.Equal(thrown.Message, reason);
    }

    [Fact(DisplayName = "[SEC][UC-028] the check constructs once, with the options and the timeout of the emitter")]
    public void The_check_uses_the_shared_constants()
    {
        var calls = new List<(string, RegexOptions, TimeSpan)>();

        var built = PatternCheck.TryBuild(
            "^a$",
            (pattern, options, timeout) =>
            {
                calls.Add((pattern, options, timeout));
                return new Regex(pattern, options, timeout);
            },
            out var reason);

        Assert.True(built);
        Assert.Equal("", reason);
        Assert.Equal([("^a$", PatternCheck.Options, PatternCheck.Timeout)], calls);
        Assert.Equal((Engine, TimeSpan.FromMilliseconds(250)), (PatternCheck.Options, PatternCheck.Timeout));
    }

    [Theory(DisplayName = "[SEC][UC-028] an empty, a null or an over-long pattern never reaches the engine")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("over")]
    public void The_engine_is_not_asked(string? pattern)
    {
        var asked = pattern == "over" ? new string('a', 1001) : pattern;

        var built = PatternCheck.TryBuild(asked, (_, _, _) => throw new InvalidOperationException(), out var reason);

        Assert.False(built);
        Assert.StartsWith("pattern is ", reason, Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-028] an exception that says nothing about the pattern is not taken for a refusal")]
    public void Another_exception_is_not_caught() => Assert.Throws<InvalidOperationException>(
        () => PatternCheck.TryBuild("a", (_, _, _) => throw new InvalidOperationException(), out _));

    [Fact(DisplayName = "[SEC][UC-028] the reason is one line: controls and line separators are escaped")]
    public void The_reason_is_one_line()
    {
        PatternCheck.TryBuild("a", (_, _, _) => throw new ArgumentException("x\ny\u2028z\u2029"), out var reason);

        Assert.Equal("x\\u000Ay\\u2028z\\u2029", reason);
    }
}
