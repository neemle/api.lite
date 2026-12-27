using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;
using static Neemle.ApiLite.Tests.ValidationNestedFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedObjectGateTests
{
    private const string Rule = """
        public sealed class Rule { [Required] public string? A { get; set; } }
        public sealed class Unruled { public string? A { get; set; } }
        public sealed class Box<T> { [Required] public string? A { get; set; } }
        public readonly record struct Pair([property: Required] string? A);
        public interface IRule { string? A { get; } }
        public abstract class Shape { [Required] public string? A { get; set; } }
        """;

    private static Built Hosted(string member) =>
        Build(Rule + "public sealed class Host { [Valid] public " + member + " Member { get; set; } }");

    [Theory(DisplayName = "[UC-025] [Valid] on a member of a type it does not take is one APILITE042, and no rule")]
    [InlineData("int")]
    [InlineData("string?")]
    [InlineData("Guid")]
    [InlineData("Pair")]
    [InlineData("Clearable<Pair>")]
    [InlineData("Box<Rule>")]
    [InlineData("IEnumerable<Rule>")]
    [InlineData("Rule[][]")]
    [InlineData("IRule?")]
    [InlineData("object?")]
    public void A_type_the_marker_does_not_take_is_refused(string member)
    {
        var built = Hosted(member);

        var found = Assert.Single(built.Findings("APILITE042"));
        Assert.Equal(DiagnosticSeverity.Error, found.Severity);
        var text = found.GetMessage();
        Assert.StartsWith("The [Valid] on 'Member' cannot check a member of type '", text, Ordinal);
        Assert.Contains("it takes a class or record class of this project", text, Ordinal);
        Assert.Contains("Give the member a type the attribute takes, or remove the attribute", text, Ordinal);
        Assert.DoesNotContain("Probe.Host", built.Text, Ordinal);
    }

    [Theory(DisplayName = "[UC-025] [Valid] on a class that cannot be validated names why, and the remedy")]
    [InlineData("Unruled", "it declares no validation rule that is checked")]
    [InlineData("Uri", "it is declared in a referenced assembly")]
    public void A_class_that_has_no_validator_is_refused(string member, string reason)
    {
        var built = Hosted(member);

        var found = Assert.Single(built.Findings("APILITE042"));
        var text = found.GetMessage();
        Assert.Contains("is not one: " + reason + ")", text, Ordinal);
        Assert.Contains(
            "The rule is not emitted. Give the member a class or record class of this project", text, Ordinal);
        Assert.EndsWith("or remove [Valid] and check the nested value in the action.", text, Ordinal);
        Assert.DoesNotContain("Probe.Host", built.Text, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] an abstract class is a target: its own rules are checked for the declared type")]
    public void An_abstract_class_is_a_target()
    {
        var built = Hosted("Shape");

        Assert.Empty(built.Run.Diagnostics);
        Assert.Contains("Probe.Host", built.Text, Ordinal);
    }

    private const string Chain = """
        public sealed class Leaf { [Required] public string? A { get; set; } }
        public sealed class Bare { public string? A { get; set; } }
        public sealed class Mid { [Valid] public Leaf? Leaf { get; set; } }
        public sealed class Dead { [Valid] public Bare? Bare { get; set; } }
        public sealed class Outer { [Valid] public Mid? Mid { get; set; } [Valid] public Dead? Dead { get; set; } }
        """;

    [Fact(DisplayName = "[UC-025] a type whose only rule is [Valid] has a validator when it reaches a rule")]
    public void A_valid_only_type_has_a_validator_when_it_reaches_a_rule()
    {
        var built = Build(Chain);
        var assembly = built.Source.Assembly;

        Assert.True(ValidationGenerator.HasValidator(built.Source.GetTypeByMetadataName("Probe.Mid")!, assembly));
        Assert.True(ValidationGenerator.HasValidator(built.Source.GetTypeByMetadataName("Probe.Outer")!, assembly));
        Assert.False(ValidationGenerator.HasValidator(built.Source.GetTypeByMetadataName("Probe.Dead")!, assembly));
        Assert.True(ValidationGenerator.HasRules(built.Source.GetTypeByMetadataName("Probe.Dead")!));
        Assert.Equal(["Mid"], ValidationGenerator.RuledProperties(built.Source.GetTypeByMetadataName("Probe.Outer")!));
    }

    [Fact(DisplayName = "[UC-025] a refused edge is reported where it is written, a cascade that reaches a rule stays")]
    public void A_chain_reports_each_refused_edge_and_keeps_the_good_one()
    {
        var built = Build(Chain);

        var refused = built.Findings("APILITE042").Select(f => f.GetMessage()).ToArray();
        Assert.Equal(2, refused.Length);
        Assert.Contains(refused, text => text.StartsWith("The [Valid] on 'Bare'", Ordinal));
        Assert.Contains(refused, text => text.StartsWith("The [Valid] on 'Dead'", Ordinal));
        var assembly = built.Load();
        var leaf = New(assembly, "Leaf", ("A", null));
        var outer = New(assembly, "Outer", ("Mid", New(assembly, "Mid", ("Leaf", leaf))));
        Assert.Equal("A is required", One(assembly, outer));
    }

    [Fact(DisplayName = "[UC-025] [Valid] on a constructor parameter is APILITE049 like every validation attribute")]
    public void A_marker_on_a_constructor_parameter_is_reported()
    {
        var built = Build(Rule + "public sealed record Holder([Valid] Rule? Member);");

        var found = Assert.Single(built.Findings("APILITE049"));
        Assert.Contains("[Valid] on parameter 'Member' of 'Holder'", found.GetMessage(), Ordinal);
    }

    [Fact(DisplayName = "[UC-025] a type from a project reference is not a target: the overload would not be visible")]
    public void A_type_of_a_referenced_project_is_refused()
    {
        var references = GeneratorCompileHarness.PlatformReferences();
        var far = "public sealed class Far { [Required] public string? A { get; set; } }";
        var library = GeneratorCompileHarness.Compile(
            "NestedLib_" + Guid.NewGuid().ToString("N"), Usings.Replace("namespace Probe;", "namespace Lib;") + far,
            references, uniqueName: false);
        var consumer = GeneratorCompileHarness.Compile(
            "NestedUse_" + Guid.NewGuid().ToString("N"),
            Usings + "public sealed class Host { [Valid] public Lib.Far? Member { get; set; } }",
            [.. references, library.ToMetadataReference()]);

        var run = GeneratorCompileHarness.Run(consumer, new ValidationGenerator());

        var found = Assert.Single(run.Diagnostics, d => d.Id == "APILITE042");
        Assert.Contains("is not one: it is declared in a referenced assembly)", found.GetMessage(), Ordinal);
    }
}
