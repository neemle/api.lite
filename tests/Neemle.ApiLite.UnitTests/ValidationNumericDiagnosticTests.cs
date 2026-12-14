using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

// APIL-95 (APIL-72 L08), AC10 [UC-028]: the first REAL strict kind, end to end. APIL-92 proved the type gate with a
// synthetic kind injected through the registry; this proves it through the real ValidationGenerator and the real
// [Minimum] and [Maximum]: a member of a type they do not take is one APILITE042 Error at the attribute, the type
// they take (and its nullable) is silent and has a rule, and the rest of the body is still written.
[Trait("Layer", "Unit")]
public sealed class ValidationNumericDiagnosticTests
{
    private const string Id = "APILITE042";

    private const string SourcePath = "/proj/Probe.cs";

    private const string Accepted =
        "byte, sbyte, short, ushort, int, uint, long, ulong, float, double and decimal, and the nullable of each";

    private static readonly string[] Rejected =
        ["string", "bool", "char", "System.DateTime", "System.DateTimeOffset", "System.Guid", "Colour", "object", "Optional<string>"];

    private static readonly string[] Taken =
        ["byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "decimal"];

    private static GeneratorCompileHarness.Outcome Generate(string declarations)
    {
        var source = "using System;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\nnamespace Probe;\n"
            + "public enum Colour { Red }\n" + declarations;
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationNumericDiagnostic_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(source, path: SourcePath)],
            GeneratorCompileHarness.PlatformReferences());
        return GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
    }

    private static string TextAt(GeneratorCompileHarness.Outcome run, Diagnostic diagnostic) =>
        run.Output.SyntaxTrees.Single(t => t.FilePath == SourcePath).GetText().ToString(diagnostic.Location.SourceSpan);

    public static TheoryData<string, string> RejectedMembers()
    {
        var data = new TheoryData<string, string>();
        foreach (var attribute in new[] { "Minimum", "Maximum" })
            foreach (var type in Rejected) data.Add(attribute, type);
        return data;
    }

    public static TheoryData<string, string> TakenMembers()
    {
        var data = new TheoryData<string, string>();
        foreach (var attribute in new[] { "Minimum", "Maximum" })
            foreach (var type in Taken.Concat(Taken.Select(t => t + "?"))) data.Add(attribute, type);
        return data;
    }

    [Theory(DisplayName = "[UC-028] a bound on a member of a type it does not take is one Error at the attribute, naming the "
                          + "attribute, the type and the accepted types")]
    [MemberData(nameof(RejectedMembers))]
    public void A_rejected_type_is_one_error(string attribute, string type)
    {
        var run = Generate($"public sealed class Body {{ [{attribute}(1)] public {type} V {{ get; set; }} }}");

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(Id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(attribute + "(1)", TextAt(run, diagnostic));
        var message = diagnostic.GetMessage();
        Assert.Contains($"[{attribute}]", message, Ordinal);
        Assert.Contains("'V'", message, Ordinal);
        Assert.Contains($"'{Shown(type)}'", message, Ordinal);
        Assert.Contains(Accepted, message, Ordinal);
        Assert.DoesNotContain(run.Result.GeneratedTrees, t => t.FilePath.EndsWith("ApiLite.Validators.g.cs", Ordinal));
    }

    private static string Shown(string type) => type switch
    {
        "System.DateTime" => "DateTime",
        "System.DateTimeOffset" => "DateTimeOffset",
        "System.Guid" => "Guid",
        _ => type,
    };

    [Theory(DisplayName = "[UC-028] every accepted type and its nullable reports nothing and gets a rule")]
    [MemberData(nameof(TakenMembers))]
    public void An_accepted_type_reports_nothing(string attribute, string type)
    {
        var run = Generate($"public sealed class Body {{ [{attribute}(1)] public {type} V {{ get; set; }} }}");

        Assert.Empty(run.Diagnostics);
        var generated = run.Text("ApiLite.Validators.g.cs");
        Assert.Contains(attribute == "Minimum" ? "V must be at least 1" : "V must be at most 1", generated, Ordinal);
    }

    [Fact(DisplayName = "[UC-028] a rejected member emits no rule, and a valid member of the same type still does")]
    public void A_rejected_member_leaves_the_valid_one()
    {
        var run = Generate("""
            public sealed class Body
            {
                [Minimum(1)] public string Bad { get; set; } = "";
                [Maximum(9)] public int Good { get; set; }
                [Minimum(2)] public int AlsoGood { get; set; }
                [Maximum(3)] public Guid AlsoBad { get; set; }
            }
            """);

        Assert.Equal([Id, Id], run.Diagnostics.Select(d => d.Id).ToArray());
        Assert.All(run.Diagnostics, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        var generated = run.Text("ApiLite.Validators.g.cs");
        Assert.Contains("Good must be at most 9", generated, Ordinal);
        Assert.Contains("AlsoGood must be at least 2", generated, Ordinal);
        Assert.DoesNotContain("Bad", generated, Ordinal);
    }

    [Fact(DisplayName = "[UC-028] the descriptor is the one of APILITE042: id, severity and title")]
    public void The_descriptor_is_the_one_of_the_type_gate()
    {
        Assert.Equal(Id, ValidationGenerator.TypeNotTaken.Id);
        Assert.Equal(DiagnosticSeverity.Error, ValidationGenerator.TypeNotTaken.DefaultSeverity);
        Assert.Equal("A validation attribute is on a member of a type it does not take", ValidationGenerator.TypeNotTaken.Title.ToString());
    }

    [Fact(DisplayName = "[UC-028] a bound on a generic member is judged at the closed type, a taken one silent and a refused one reported")]
    public void A_generic_member_is_judged_at_the_closed_type()
    {
        var run = Generate("""
            public class Box<T> { [Minimum(1)] public virtual T Value { get; set; } = default!; }
            public sealed class IntBox : Box<int> { }
            public sealed class StrBox : Box<string> { }
            """);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(Id, diagnostic.Id);
        Assert.Equal("StrBox", TextAt(run, diagnostic));
    }

    [Fact(DisplayName = "[UC-028] a bound on an Optional or a Clearable of a number is silent, and on a wrapper of text is reported")]
    public void A_wrapper_is_judged_by_what_it_holds()
    {
        var run = Generate("""
            public sealed class Body
            {
                [Minimum(1)] public Optional<int> A { get; set; }
                [Maximum(1)] public Optional<double?> B { get; set; }
                [Minimum(1)] public Clearable<decimal> C { get; set; }
                [Maximum(1)] public Optional<string> D { get; set; }
            }
            """);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(Id, diagnostic.Id);
        Assert.Equal("Maximum(1)", TextAt(run, diagnostic));
        Assert.Contains("'Optional<string>'", diagnostic.GetMessage(), Ordinal);
    }

    // ------------------------------------------------------------------------------------------------------------
    // The bound sanity report (AC9, round 2 F1): a (double) bound that is NaN or an infinity, or that decimal cannot
    // hold exactly (outside its range, or with more digits than it keeps) on a member compared in decimal, is the same
    // APILITE042 Error as a type that is not taken, with the reason where the accepted types are.
    // ------------------------------------------------------------------------------------------------------------

    private const string NotFinite = "a bound that is not NaN or an infinity";

    private const string NotDecimal = "a bound that decimal holds exactly";

    private const string TooBigForLong =
        "a bound inside the range of long (-9223372036854775808 to 9223372036854775807; 7.313342809416E+19 is not)";

    private const string NotInRange = "a bound inside the range of int (-2147483648 to 2147483647; 9223372036854775807 is not)";

    public static TheoryData<string, string, string> BadBounds() => new()
    {
        { "Minimum(double.NaN)", "decimal", NotFinite },
        { "Maximum(1E+30)", "decimal", NotDecimal },
        { "Minimum(double.PositiveInfinity)", "int", NotFinite },
        { "Minimum(double.NaN)", "double", NotFinite },
        { "Minimum(1E-30)", "decimal?", NotDecimal },
        { "Maximum(double.NegativeInfinity)", "float", NotFinite },
        { "Minimum(1.2345678901234567E-20)", "decimal", NotDecimal },
        { "Maximum(1E+30)", "long", NotDecimal },
        { "Minimum(1E+30)", "Optional<decimal>", NotDecimal },
        { "Maximum(double.PositiveInfinity)", "Optional<double>", NotFinite },
        { "Minimum(double.NaN)", "Clearable<decimal>", NotFinite },
        { "Maximum(double.NaN)", "double?", NotFinite },
        { "Minimum(double.NegativeInfinity)", "ulong", NotFinite },
        // 16 digits at a scale of 29: decimal keeps 28, so the parse drops the last digit and the emit would be inexact.
        { "Minimum(5.751071823116781E-14)", "decimal", NotDecimal },
        { "Maximum(1E-29)", "decimal", NotDecimal },
        // A whole-number bound outside the range of the member (APIL-97, L09): was a sound bound that always accepts.
        { "Maximum(long.MaxValue)", "int", NotInRange },
        // A double that decimal holds in the digits of its shortest text, whole, and beyond the range of a long.
        { "Minimum(7.313342809416E+19)", "long", TooBigForLong },
    };

    [Theory(DisplayName = "[SEC][UC-025][UC-028] a bound a number cannot be compared with is one APILITE042 Error at the attribute, with the reason")]
    [MemberData(nameof(BadBounds))]
    public void A_bad_bound_is_one_error(string attribute, string type, string reason)
    {
        var run = Generate($"public sealed class Body {{ [{attribute}] public {type} V {{ get; set; }} }}");

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(Id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(attribute, TextAt(run, diagnostic));
        var message = diagnostic.GetMessage();
        Assert.Contains($"'{type}'", message, Ordinal);
        Assert.Contains("it takes " + reason, message, Ordinal);
        // The report is the build failing: what is written for the bound still compiles without an error.
        Assert.DoesNotContain(run.Output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    public static TheoryData<string, string> SoundBounds() => new()
    {
        { "Minimum(1.5)", "int" },
        { "Maximum(0.1)", "decimal" },
        { "Minimum(1E+30)", "double" },
        { "Maximum(1E+30)", "float" },
        { "Maximum(1E+30)", "Optional<double>" },
        { "Minimum(1E+20)", "decimal" },
        { "Minimum(5)", "decimal" },
        { "Maximum(long.MaxValue)", "long" },
        { "Maximum(long.MaxValue)", "decimal" },
        { "Maximum(long.MaxValue)", "float" },
        { "Minimum(1E-28)", "decimal?" },
        { "Maximum(0.30000000000000004)", "Clearable<decimal>" },
        // A double that decimal holds in the digits of its shortest text, whatever the cast of the decimal back says.
        { "Minimum(123.45678901234567)", "int" },
        { "Minimum(100.00000000000001)", "decimal" },
        { "Maximum(97065999.96313791)", "decimal" },
        { "Minimum(7.313342809416E+19)", "decimal" },
        { "Maximum(1E-23)", "decimal" },
        { "Maximum(1E-28)", "decimal" },
        { "Minimum(-0.0)", "decimal" },
        { "Maximum(-0.0)", "int" },
        // A float or a double member compares as a double, nullable or not: a bound decimal cannot hold is sound.
        { "Minimum(1E+30)", "double?" },
        { "Maximum(1E+30)", "float?" },
    };

    [Theory(DisplayName = "[SEC][UC-025][UC-028] a sound bound reports nothing: a fraction on an integer, a decimal bound, a big bound on a double")]
    [MemberData(nameof(SoundBounds))]
    public void A_sound_bound_reports_nothing(string attribute, string type)
    {
        var run = Generate($"public sealed class Body {{ [{attribute}] public {type} V {{ get; set; }} }}");

        Assert.Empty(run.Diagnostics);
    }

    [Fact(DisplayName = "[SEC][UC-025][UC-028] a bad bound is reported once where it is declared, and in the closed type for a generic declaration")]
    public void A_bad_bound_is_reported_where_it_is_declared()
    {
        var run = Generate("""
            public class Base { [Minimum(double.NaN)] public virtual decimal V { get; set; } }
            public sealed class Derived : Base { public override decimal V { get; set; } }
            public class Box<T> { [Maximum(1E+30)] public virtual T Value { get; set; } = default!; }
            public sealed class IntBox : Box<int> { }
            public sealed class Open<U> : Box<U> { }
            """);

        var texts = run.Diagnostics.Select(d => (d.Id, TextAt(run, d))).OrderBy(t => t.Item2, StringComparer.Ordinal).ToArray();
        Assert.Equal([(Id, "IntBox"), (Id, "Minimum(double.NaN)")], texts);
    }

    [Fact(DisplayName = "[SEC][UC-025][UC-028] a bad bound and a valid rule on one type: the valid rule is still written")]
    public void A_bad_bound_leaves_the_other_rules()
    {
        var run = Generate("""
            public sealed class Body
            {
                [Minimum(double.NaN)] public decimal Bad { get; set; }
                [Maximum(9)] public int Good { get; set; }
            }
            """);

        Assert.Equal(Id, Assert.Single(run.Diagnostics).Id);
        Assert.Contains("Good must be at most 9", run.Text("ApiLite.Validators.g.cs"), Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025][UC-028] a rule on a type that holds a type parameter is not judged at the declaration")]
    public void An_open_declaration_is_not_judged()
    {
        var run = Generate("""
            public class Box<T>
            {
                [Minimum(1)] public virtual T[] Items { get; set; } = [];
                [Maximum(1)] public virtual System.Collections.Generic.List<T> Listed { get; set; } = [];
            }
            """);

        Assert.Empty(run.Diagnostics);
    }
}
