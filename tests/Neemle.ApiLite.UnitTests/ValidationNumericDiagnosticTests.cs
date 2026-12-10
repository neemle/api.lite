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

    [Fact(DisplayName = "[UC-028] a rule on a type that holds a type parameter is not judged at the declaration")]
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
