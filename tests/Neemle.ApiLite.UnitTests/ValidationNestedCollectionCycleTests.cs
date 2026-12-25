using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;
using static Neemle.ApiLite.Tests.ValidationNestedFixture;
using static Neemle.ApiLite.Tests.ValidationWatchdog;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedCollectionCycleTests
{
    private const string Self = """
        public sealed class A
        {
            [Required] public string? Name { get; set; }
            [Valid] public List<A>? Children { get; set; }
        }
        """;

    private const string Two = """
        public sealed class A
        {
            [Required] public string? Name { get; set; }
            [Valid] public List<B>? Bs { get; set; }
        }
        public sealed class B { [Required] public string? Tag { get; set; } [Valid] public A[]? As { get; set; } }
        """;

    private const string Mixed = """
        public sealed class A { [Required] public string? Name { get; set; } [Valid] public B? B { get; set; } }
        public sealed class B
        {
            [Required] public string? Tag { get; set; }
            [Valid] public IReadOnlyList<A>? As { get; set; }
        }
        """;

    private const string Wrapped = """
        public sealed class A
        {
            [Required] public string? Name { get; set; }
            [Valid] public Optional<List<A>> Children { get; set; }
        }
        """;

    private const string Bare = """
        public sealed class A { [Valid] public IReadOnlyCollection<B>? Bs { get; set; } }
        public sealed class B { [Valid] public List<A>? As { get; set; } [Required] public string? Tag { get; set; } }
        """;

    private const string Leaving = """
        public sealed class A
        {
            [Required] public string? Name { get; set; }
            [Valid] public List<A>? Children { get; set; }
            [Valid] public List<D>? Ds { get; set; }
        }
        public sealed class D { [Required] public string? Code { get; set; } }
        """;

    [Theory(DisplayName = "[SEC][UC-025] a cycle through a collection generates and builds with no recursive call")]
    [InlineData(Self, "Name is required")]
    [InlineData(Two, "Name is required")]
    [InlineData(Mixed, "Name is required")]
    [InlineData(Wrapped, "Name is required")]
    [InlineData(Bare, null)]
    public void A_cycle_through_a_collection_writes_no_cascade(string source, string? own)
    {
        var built = RunWithWatchdog(() => Build(source));
        var assembly = RunWithWatchdog(built.Load);

        Assert.NotEmpty(built.Run.Diagnostics);
        Assert.All(built.Run.Diagnostics, d => Assert.Equal("APILITE045", d.Id));
        Assert.DoesNotContain("Validate(__valid", built.Text, Ordinal);
        Assert.False(HasTwoArgument(assembly, "A"));
        Assert.Equal(own, One(assembly, New(assembly, "A")));
    }

    [Fact(DisplayName = "[SEC][UC-025] a type on a cycle through a list keeps its rules, an edge that leaves it stays")]
    public void An_edge_that_leaves_the_cycle_is_still_cascaded()
    {
        var built = RunWithWatchdog(() => Build(Leaving));
        var assembly = RunWithWatchdog(built.Load);

        Assert.Single(built.Findings("APILITE045"));
        Assert.True(HasTwoArgument(assembly, "D"));
        Assert.False(HasTwoArgument(assembly, "A"));
        Assert.Equal("Name is required", One(assembly, New(assembly, "A")));
        var bad = New(assembly, "D", ("Code", null));
        var ds = Activator.CreateInstance(typeof(List<>).MakeGenericType(bad.GetType()))!;
        ds.GetType().GetMethod("Add")!.Invoke(ds, [bad]);
        Assert.Equal("Code is required", One(assembly, New(assembly, "A", ("Name", "n"), ("Ds", ds))));
    }

    [Theory(DisplayName = "[SEC][UC-025] the walk over a cycle through a collection ends and visits each type once")]
    [InlineData(Self, "A", 1)]
    [InlineData(Two, "A", 2)]
    [InlineData(Two, "B", 2)]
    [InlineData(Mixed, "A", 2)]
    [InlineData(Wrapped, "A", 1)]
    [InlineData(Bare, "A", 2)]
    public void The_walk_visits_each_distinct_type_once(string source, string root, int distinct)
    {
        var built = RunWithWatchdog(() => Build(source));
        var visited = RunWithWatchdog(
            () => ValidTargets.Walk(built.Source.GetTypeByMetadataName("Probe." + root)!, built.Source.Assembly));

        Assert.Equal(distinct, visited.Count);
        Assert.Equal(distinct, visited.Select(type => type.ToDisplayString()).Distinct().Count());
    }
}
