using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ValidationItemsTests;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationReportTests
{
    private const string BadRequired = "Required(ErrorMessage = \"{Unknown}\")";

    private const string Omitted = "The rule is not emitted";

    private static string At(GeneratorCompileHarness.Outcome outcome, Diagnostic diagnostic) => outcome.Output
        .SyntaxTrees.Single(tree => tree.FilePath == diagnostic.Location.GetLineSpan().Path).GetText()
        .ToString(diagnostic.Location.SourceSpan);

    [Theory(DisplayName = "a bad [Required] text that a size rule elsewhere in the chain activates is one report "
                          + "at the attribute, however many types inherit it")]
    [InlineData("""
        public class Base { [MinItems(1)] public virtual string[]? V { get; set; } }
        public class Basket : Base { [Required(ErrorMessage = "{Unknown}")] public override string[]? V { get; set; } }
        public class Big : Basket { }
        public class Huge : Basket { }
        """)]
    [InlineData("""
        public class Base { [Required(ErrorMessage = "{Unknown}")] public virtual string[]? V { get; set; } }
        public class Heir : Base { [MinItems(1)] public override string[]? V { get; set; } }
        public class Big : Heir { }
        public class Huge : Heir { }
        """)]
    [InlineData("""
        public class Base { [Required(ErrorMessage = "{Unknown}")] public virtual string[]? V { get; set; } }
        public class Left : Base { [MinItems(1)] public override string[]? V { get; set; } }
        public class Right : Base { [MaxItems(1)] public override string[]? V { get; set; } }
        """)]
    [InlineData("""
        public class Box<T> { [Required(ErrorMessage = "{Unknown}")] public virtual int[]? V { get; set; } }
        public class Heir : Box<int> { [MinItems(1)] public override int[]? V { get; set; } }
        public class Other : Box<string> { [MinItems(1)] public override int[]? V { get; set; } }
        """)]
    public void A_bad_required_text_is_one_report_at_the_attribute(string declarations)
    {
        var outcome = Generate(declarations);

        var diagnostic = Assert.Single(outcome.Diagnostics);
        Assert.Equal("APILITE041", diagnostic.Id);
        Assert.Equal(BadRequired, At(outcome, diagnostic));
    }

    [Theory(DisplayName = "[SEC][UC-025] a size rule with a negative bound is reported and not written")]
    [InlineData("MinItems(-1)", "d.V?.Count < -1")]
    [InlineData("MaxItems(-1)", "d.V?.Count > -1")]
    public void A_negative_size_bound_writes_no_check(string written, string check)
    {
        var alone = Generate($$"""public sealed class Body { [{{written}}] public List<int>? V { get; set; } }""");
        var beside = Generate($$"""
            public sealed class Body { [{{written}}, Required(ErrorMessage = "x")] public List<int>? V { get; set; } }
            """);

        Assert.Contains(Omitted, Assert.Single(alone.Diagnostics).GetMessage(), Ordinal);
        Assert.Empty(alone.Text("ApiLite.Validators.g.cs"));
        var generated = GeneratorCompileHarness.Flat(beside.Text("ApiLite.Validators.g.cs"));
        Assert.DoesNotContain(check, generated, Ordinal);
        Assert.Contains("if (d.V is null)", generated, Ordinal);
    }

    [Theory(DisplayName = "a report that leaves the rule written does not say it is not emitted")]
    [InlineData("MinItems(3), MaxItems(2)", "int[]?", "d.V?.Length < 3")]
    [InlineData("Minimum(3), Maximum(2)", "int", "V must be at least 3")]
    [InlineData("Minimum(double.NaN)", "decimal", "V must be at least NaN")]
    [InlineData("Maximum(300)", "byte", "V must be at most 300")]
    public void A_report_of_a_written_rule_says_no_such_thing(string written, string type, string check)
    {
        var outcome = Generate($$"""public sealed class Body { [{{written}}] public {{type}} V { get; set; } }""");

        var diagnostic = Assert.Single(outcome.Diagnostics);
        Assert.DoesNotContain(Omitted, diagnostic.GetMessage(), Ordinal);
        Assert.EndsWith("Change what the attribute is written with, or remove the attribute.",
            diagnostic.GetMessage(), Ordinal);
        Assert.Contains(check, GeneratorCompileHarness.Flat(outcome.Text("ApiLite.Validators.g.cs")), Ordinal);
    }

    [Theory(DisplayName = "a pair split over an override is one report, however many types inherit it")]
    [InlineData("MaxItems(2)", "MinItems(3)", "List<int>")]
    [InlineData("Maximum(2)", "Minimum(3)", "int")]
    public void A_split_pair_is_one_report(string under, string over, string type)
    {
        var outcome = Generate($$"""
            public class Under { [{{under}}] public virtual {{type}} V { get; set; } = default!; }
            public class Over : Under { [{{over}}] public override {{type}} V { get; set; } = default!; }
            public class Big : Over { }
            public class Huge : Big { }
            """);

        Assert.Equal("Over", At(outcome, Assert.Single(outcome.Diagnostics)));
    }

    private static readonly GeneratorCompileHarness.Uncompilable NarrowedGetter = new(
        "one row overrides a property with a private getter",
        "CS0507 'Over.V.get': cannot change access modifiers");

    [Theory(DisplayName = "a fault an override in the source brings about is one report, however many types "
                          + "inherit it")]
    [InlineData("[MinItems(1)] public virtual IReadOnlyList<int>? V => null;",
        "public override System.Collections.ObjectModel.ReadOnlyCollection<int>? V => null;", "APILITE042")]
    [InlineData("[Required] public virtual string? V { get; set; }",
        "public override string? V { private get; set; }", "APILITE032")]
    public void A_fault_of_an_override_is_one_report(string declared, string overriding, string id)
    {
        var outcome = Generate($$"""
            public class Under { {{declared}} }
            public class Over : Under { {{overriding}} }
            public class Big : Over { }
            public class Huge : Big { }
            """, NarrowedGetter);

        Assert.Equal(id, Assert.Single(outcome.Diagnostics).Id);
    }

    [Theory(DisplayName = "an interface rule a base type leaves unread is one report, however many types inherit it")]
    [InlineData("class")]
    [InlineData("record")]
    public void An_unread_interface_rule_is_one_report_down_a_chain(string kind)
    {
        var outcome = Generate($$"""
            public interface INamed { [Required] string? Name { get; set; } }
            public {{kind}} Over : INamed { public string? Name { get; set; } }
            public {{kind}} Big : Over { }
            public {{kind}} Huge : Big { }
            public abstract {{kind}} Between : Over { }
            public {{kind}} Leaf : Between { }
            """);

        Assert.Equal("Over", At(outcome, Assert.Single(outcome.Diagnostics)));
    }

    [Theory(DisplayName = "a fault a generic chain brings about is reported once")]
    [InlineData("""
        public class Under<T> { [MaxItems(2)] public virtual int[]? V { get; set; } public T? Extra { get; set; } }
        public class Over<T> : Under<T> { [MinItems(3)] public override int[]? V { get; set; } }
        public class Words : Over<string> { }
        public class Deeper : Words { }
        """)]
    [InlineData("""
        public interface INamed { [Required] string? Name { get; set; } }
        public class Box<T> : INamed { public string? Name { get; set; } public T? Extra { get; set; } }
        public class Words : Box<string> { }
        public class Deeper : Words { }
        """)]
    public void A_fault_of_a_generic_chain_is_one_report(string declarations)
    {
        var outcome = Generate(declarations);

        Assert.Single(outcome.Diagnostics);
    }

    [Theory(DisplayName = "[SEC][UC-025] a rule on a static interface member is one report, at the interface")]
    [InlineData("public interface INamed { [Required] static abstract string? Name { get; } }",
        "public class Body : INamed { public static string? Name => null; }")]
    [InlineData("public interface INamed { [Required] static string? Name => null; }",
        "public class Body : INamed { }")]
    public void A_rule_on_a_static_interface_member_is_reported(string contract, string body)
    {
        var outcome = Generate(contract + "\n" + body);

        Assert.Equal("APILITE032", Assert.Single(outcome.Diagnostics).Id);
    }

    [Fact(DisplayName = "two file-local types of one name in two files are each reported")]
    public void File_local_types_of_one_name_are_each_reported()
    {
        const string source = """
            using Neemle.ApiLite.Validation;
            namespace Probe;
            file sealed class Batch { [Email(ErrorMessage = "{No}")] public string? V { get; set; } }
            """;
        var compilation = GeneratorCompileHarness.Compile(
            "ReportTwoFiles",
            [GeneratorCompileHarness.Parse(source, path: "/proj/A.cs"),
             GeneratorCompileHarness.Parse(source, path: "/proj/B.cs")],
            GeneratorCompileHarness.PlatformReferences());

        var outcome = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());

        Assert.Equal(["/proj/A.cs", "/proj/B.cs"],
            outcome.Diagnostics.Select(d => d.Location.GetLineSpan().Path).Order(StringComparer.Ordinal));
    }
}
