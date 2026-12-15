using Microsoft.CodeAnalysis;
using Xunit;
using static Neemle.ApiLite.Tests.ValidationItemsTests;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationRestatedTests
{
    private static string At(GeneratorCompileHarness.Outcome outcome, Diagnostic diagnostic) => outcome.Output
        .SyntaxTrees.Single(tree => tree.FilePath == diagnostic.Location.GetLineSpan().Path).GetText()
        .ToString(diagnostic.Location.SourceSpan);

    private static string[] Where(GeneratorCompileHarness.Outcome outcome) =>
        [.. outcome.Diagnostics.Select(d => d.Id + "@" + At(outcome, d)).Order(StringComparer.Ordinal)];

    private const string Rows = "public interface IRows { [MinItems(2)] int[]? Rows { get; set; } }\n";

    [Theory(DisplayName = "[SEC][UC-025] an interface rule is judged against the property the validator reads at the "
                          + "type, not the one that implements the interface")]
    [InlineData("public class Base : IRows { [MinItems(2)] public int[]? Rows { get; set; } }"
                + "public class Body : Base { public new int[]? Rows { get; set; } } public class Leaf : Body { }",
        "APILITE032@Body")]
    [InlineData("public class Base : IRows { [MinItems(2)] public int[]? Rows { get; set; } }"
                + "public class Body : Base { [MinItems(2)] public new int[]? Rows { get; set; } } "
                + "public class Leaf : Body { }", "")]
    [InlineData("public class Base : IRows { public int[]? Rows { get; set; } }"
                + "public class Body : Base { [MinItems(2)] public new int[]? Rows { get; set; } }",
        "APILITE032@Base")]
    [InlineData("public abstract class Base : IRows { public int[]? Rows { get; set; } }"
                + "public class Body : Base { [MinItems(2)] public new int[]? Rows { get; set; } }", "")]
    [InlineData("public abstract class Base : IRows { [MinItems(2)] public abstract int[]? Rows { get; set; } }"
                + "public class Body : Base { public override int[]? Rows { get; set; } }", "")]
    [InlineData("public abstract class Base : IRows { public abstract int[]? Rows { get; set; } }"
                + "public class Body : Base { public override int[]? Rows { get; set; } }", "APILITE032@Body")]
    public void The_property_the_validator_reads_decides(string declarations, string expected)
    {
        var outcome = Generate(Rows + declarations);

        Assert.Equal(expected.Length == 0 ? [] : expected.Split(','), Where(outcome));
    }

    [Fact(DisplayName = "an abstract base that states no rule does not make a heir's own restated rule a report")]
    public void A_heir_that_states_the_rule_on_a_new_property_is_silent()
    {
        var outcome = Generate("""
            public interface IValue { [Required] string? V { get; set; } }
            public abstract class AB : IValue { public string? V { get; set; } }
            public class Body : AB { [Required] public new string? V { get; set; } }
            """);

        Assert.Empty(outcome.Diagnostics);
    }

    [Fact(DisplayName = "an interface rule written again on an open type parameter is not reported, and the closed "
                        + "heir enforces it")]
    public void A_restated_strict_rule_on_an_open_parameter_is_silent()
    {
        var (assembly, _) = Build("""
            public interface IBox<T> { [MinItems(2)] T V { get; } }
            public class Box<T> : IBox<T> { [MinItems(2)] public T V { get; set; } = default!; }
            public class Body : Box<int[]> { }
            """);

        Assert.Equal("V must have at least 2 items", Validate(assembly, "Body", Items(1)));
        Assert.Null(Validate(assembly, "Body", Items(2)));
    }

    [Fact(DisplayName = "the same rule not written on the generic base is one report, at the base")]
    public void An_unstated_strict_rule_on_an_open_parameter_is_one_report()
    {
        var outcome = Generate("""
            public interface IBox<T> { [MinItems(2)] T V { get; } }
            public class Box<T> : IBox<T> { public T V { get; set; } = default!; }
            public class Body : Box<int[]> { }
            public class Leaf : Body { }
            """);

        Assert.Equal(["APILITE032@Box"], Where(outcome));
    }

    [Fact(DisplayName = "a rule group the open generic base judges only in part is reported again where it closes")]
    public void A_mixed_group_is_reported_at_the_base_and_at_the_closing_heir()
    {
        var outcome = Generate("""
            public interface IMix<T> where T : class { [Required, MinItems(1)] T V { get; } }
            public class Box<T> : IMix<T> where T : class { public T V { get; set; } = default!; }
            public class Body : Box<List<int>> { }
            """);

        Assert.Equal(["APILITE032@Body", "APILITE032@Box"], Where(outcome));
    }

    [Theory(DisplayName = "a pair split over an override is reported once, at the type that first holds both bounds")]
    [InlineData("MaxItems(2)", "MinItems(3)", "int[]")]
    [InlineData("Maximum(2)", "Minimum(3)", "int")]
    public void A_split_pair_is_not_repeated_by_an_override_without_attributes(string under, string over, string type)
    {
        var outcome = Generate($$"""
            public class Base { [{{under}}] public virtual {{type}} V { get; set; } = default!; }
            public class Limited : Base { [{{over}}] public override {{type}} V { get; set; } = default!; }
            public class Mid : Limited { public override {{type}} V { get; set; } = default!; }
            public class Body : Mid { public override {{type}} V { get; set; } = default!; }
            public class Leaf : Body { }
            """);

        Assert.Equal(["APILITE042@Limited"], Where(outcome));
    }

    [Fact(DisplayName = "an override that restates a bound of its own is judged again")]
    public void An_override_with_attributes_of_its_own_is_reported_for_itself()
    {
        var outcome = Generate("""
            public class Base { [MaxItems(2)] public virtual int[] V { get; set; } = default!; }
            public class Limited : Base { [MinItems(3)] public override int[] V { get; set; } = default!; }
            public class Body : Limited { [MinItems(4)] public override int[] V { get; set; } = default!; }
            """);

        Assert.Equal(["APILITE042@Body", "APILITE042@Limited"], Where(outcome));
    }
}
