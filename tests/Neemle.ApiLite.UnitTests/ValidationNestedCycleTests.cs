using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;
using static Neemle.ApiLite.Tests.ValidationNestedFixture;
using static Neemle.ApiLite.Tests.ValidationWatchdog;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedCycleTests
{
    private const string Two = """
        public sealed class A { [Required] public string? Name { get; set; } [Valid] public B? B { get; set; } }
        public sealed class B { [Required] public string? Tag { get; set; } [Valid] public A? A { get; set; } }
        """;

    private const string Self = """
        public sealed class A { [Required] public string? Name { get; set; } [Valid] public A? Next { get; set; } }
        """;

    private const string Three = """
        public sealed class A
        {
            [Required] public string? Name { get; set; }
            [Valid] public B? B { get; set; }
            [Valid] public D? D { get; set; }
        }
        public sealed class B { [Valid] public C? C { get; set; } }
        public sealed class C { [Required] public string? Id { get; set; } [Valid] public A? A { get; set; } }
        public sealed class D { [Required] public string? Code { get; set; } }
        """;

    private const string Diamond = """
        public sealed class A { [Valid] public B? B { get; set; } [Valid] public C? C { get; set; } }
        public sealed class B { [Valid] public D? D { get; set; } }
        public sealed class C { [Valid] public D? D { get; set; } }
        public sealed class D { [Required] public string? Code { get; set; } }
        """;

    internal static (Built Built, int Visited, int Distinct) Walked(string source, string root)
    {
        var built = RunWithWatchdog(() => Build(source));
        var visited = RunWithWatchdog(
            () => ValidTargets.Walk(built.Source.GetTypeByMetadataName("Probe." + root)!, built.Source.Assembly));
        return (built, visited.Count, visited.Select(type => type.ToDisplayString()).Distinct().Count());
    }

    [Theory(DisplayName = "[SEC][UC-025] a cycle generates without a hang, the walk visits each distinct type once")]
    [InlineData(Two, "A", 2)]
    [InlineData(Two, "B", 2)]
    [InlineData(Self, "A", 1)]
    [InlineData(Three, "A", 4)]
    [InlineData(Three, "C", 4)]
    [InlineData(Diamond, "A", 4)]
    public void The_walk_visits_each_distinct_type_once(string source, string root, int distinct)
    {
        var (built, visited, found) = Walked(source, root);

        Assert.Equal(distinct, found);
        Assert.Equal(distinct, visited);
        Assert.Equal(source == Diamond, built.Run.Diagnostics.IsEmpty);
        Assert.All(built.Run.Diagnostics, d => Assert.Equal("APILITE045", d.Id));
    }

    [Fact(DisplayName = "[SEC][UC-025] A to B to A: the generated code compiles, no nested call, no second overload")]
    public void A_two_type_cycle_writes_no_cascade()
    {
        var built = RunWithWatchdog(() => Build(Two));
        var assembly = RunWithWatchdog(built.Load);

        Assert.Equal(2, built.Findings("APILITE045").Length);
        Assert.DoesNotContain("__valid", built.Text, Ordinal);
        Assert.False(HasTwoArgument(assembly, "A"));
        Assert.False(HasTwoArgument(assembly, "B"));
        var inner = New(assembly, "A", ("Name", null));
        var outer = New(assembly, "B", ("Tag", "t"), ("A", inner));
        Assert.Null(One(assembly, outer));
        Assert.Equal("Name is required", One(assembly, inner));
    }

    [Fact(DisplayName = "[SEC][UC-025] A to A: the generated code compiles and the type keeps its own rules")]
    public void A_self_cycle_writes_no_cascade()
    {
        var built = RunWithWatchdog(() => Build(Self));
        var assembly = RunWithWatchdog(built.Load);

        Assert.Single(built.Findings("APILITE045"));
        Assert.DoesNotContain("__valid", built.Text, Ordinal);
        var next = New(assembly, "A", ("Name", null));
        Assert.Null(One(assembly, New(assembly, "A", ("Name", "n"), ("Next", next))));
        Assert.Equal("Name is required", One(assembly, next));
    }

    [Fact(DisplayName = "[SEC][UC-025] a three-type cycle drops its edges, the edge that leaves it stays")]
    public void An_edge_that_leaves_a_cycle_is_still_cascaded()
    {
        var built = RunWithWatchdog(() => Build(Three));
        var assembly = RunWithWatchdog(built.Load);

        Assert.Equal(3, built.Findings("APILITE045").Length);
        Assert.True(HasTwoArgument(assembly, "D"));
        Assert.False(HasTwoArgument(assembly, "B"));
        Assert.False(HasTwoArgument(assembly, "C"));
        var a = New(assembly, "A", ("Name", "n"), ("D", New(assembly, "D", ("Code", null))));
        Assert.Equal("Code is required", One(assembly, a));
    }

    [Fact(DisplayName = "[UC-025] a diamond and a target used twice are not cycles: both paths cascade")]
    public void A_diamond_is_cascaded_on_both_paths()
    {
        var built = RunWithWatchdog(() => Build(Diamond));
        var assembly = RunWithWatchdog(built.Load);
        var bad = New(assembly, "D", ("Code", null));

        Assert.Equal("Code is required", One(assembly, New(assembly, "A", ("B", New(assembly, "B", ("D", bad))))));
        Assert.Equal("Code is required", One(assembly, New(assembly, "A", ("C", New(assembly, "C", ("D", bad))))));
        var good = New(assembly, "D", ("Code", "c"));
        Assert.Null(One(assembly, New(assembly, "A", ("C", New(assembly, "C", ("D", good))))));
    }

    [Fact(DisplayName = "[SEC][UC-025] the walk is iterative: a chain of fifty thousand nodes ends, once each")]
    public void The_walk_is_iterative_over_a_long_chain()
    {
        const int Length = 50_000;

        var visited = RunWithWatchdog(() => ValidTargets.Visit(
            0, node => node < Length ? [node + 1] : [], EqualityComparer<int>.Default));

        Assert.Equal(Length + 1, visited.Count);
        Assert.Equal(Length + 1, visited.Distinct().Count());
    }

    [Fact(DisplayName = "[SEC][UC-025] the walk over a graph that returns to its start still ends")]
    public void The_walk_ends_on_a_graph_that_returns_to_its_start()
    {
        var visited = RunWithWatchdog(() =>
        {
            var calls = 0;
            IEnumerable<string> Next(string node)
            {
                if (++calls > 100_000) throw new InvalidOperationException("the walk does not end");
                return node switch { "a" => ["b", "a"], "b" => ["c", "a"], _ => ["a", "b", "c"] };
            }

            return ValidTargets.Visit("a", Next, StringComparer.Ordinal);
        });

        Assert.Equal(["a", "b", "c"], visited);
    }
}
