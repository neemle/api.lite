using Neemle.ApiLite.Generator;
using Xunit;
using ThreeState = Neemle.ApiLite.Generator.WireShape.ThreeState;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class WireShapeDefaultTests
{
    private const string Types = """
        public sealed class Set
        {
            public int Zero { get; set; } = 0;
            public int Bare { get; set; }
            public int Written { get; set; } = default;
            public int? Absent { get; set; } = null;
            public int? Unset { get; set; } = default;
            public int? Five { get; set; } = 5;
            public string Empty { get; set; } = "";
            public string? Nothing { get; set; } = null;
            public string Forgot { get; set; } = null!;
            public List<int>? Listed { get; set; } = [];
            public Optional<int> Sent { get; set; } = default;
            public Clearable<int> Cleared { get; set; }
            public StrictNumeric<int> Strict { get; set; }
            public Optional<int> Preset { get; set; } = Optional<int>.Of(3);
        }
        public sealed record Positional(
            int A, int B = 0, int? C = null, int? D = 4, string? E = null, string F = "x", Guid G = default,
            Optional<int> H = default);
        public readonly record struct Spot(int X);
        public sealed record Held(List<Optional<int>> Each, Dictionary<string, Clearable<int>> ByKey);
        """;

    private const string Actions = """
        [Post("set")] public Task<Outcome<Set>> Take(Set body) => null!;
        [Post("positional")] public Task<Outcome<Positional>> Order(Positional body) => null!;
        [Post("none")] public Task<IResult> NoList(List<int>? ids = null) => null!;
        [Post("spot")] public Task<IResult> At(Spot spot = default) => null!;
        [Post("wrapped")] public Task<IResult> Wrapped(Optional<int> wrapped = default) => null!;
        [Post("held")] public Task<Outcome<Held>> Hold(Held body) => null!;
        """;

    private static IEnumerable<string> Defaulted(IEnumerable<WireShape.Message> messages, string name) =>
        WireFactsFixture.Single(messages, name).Members.Where(member => member.Defaulted)
            .Select(member => member.Name);

    [Fact(DisplayName = "[APIL-268] AC1 a member has a default when leaving it out keeps a value that is not null")]
    public void A_default_that_is_not_null_is_told()
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Take");

        string[] expected = ["zero", "written", "five", "empty", "listed", "preset"];
        Assert.Equal(expected, Defaulted(shape.Requests, "Set"));
        Assert.Equal(expected, Defaulted(shape.Results, "Set"));
    }

    [Fact(DisplayName = "[APIL-268] AC1 the default of a constructor parameter is read the same way")]
    public void A_constructor_default_is_told()
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Order");

        Assert.Equal(["b", "d", "f", "g"], Defaulted(shape.Requests, "Positional"));
    }

    [Fact(DisplayName = "[APIL-268] AC1 the three-state kind of a member is its wrapper")]
    public void The_wrapper_is_the_three_state_kind()
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Take");

        foreach (var messages in new[] { shape.Requests, shape.Results })
            Assert.Equal(
                ["sent=Optional", "cleared=Clearable", "strict=StrictNumeric", "preset=Optional"],
                WireFactsFixture.Single(messages, "Set").Members
                    .Where(member => member.Value.ThreeState != ThreeState.None)
                    .Select(member => member.Name + "=" + member.Value.ThreeState));
    }

    [Fact(DisplayName = "[APIL-268] AC1 an element and a map value keep the wrapper they are declared with")]
    public void A_wrapped_element_is_told()
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Hold");

        foreach (var messages in new[] { shape.Requests, shape.Results })
            Assert.Equal(
                [ThreeState.Optional, ThreeState.Clearable],
                WireFactsFixture.Single(messages, "Held").Members.Select(m => m.Value.Element!.ThreeState));
    }

    [Fact(DisplayName = "[APIL-268] AC1 a body parameter carries its default and its three-state kind")]
    public void A_body_parameter_has_the_facts_too()
    {
        var compilation = WireFactsFixture.Compile(Types, Actions);

        var list = Assert.Single(WireShapeFixture.Read(compilation, "NoList").Bodies);
        var spot = Assert.Single(WireShapeFixture.Read(compilation, "At").Bodies);
        var wrapped = Assert.Single(WireShapeFixture.Read(compilation, "Wrapped").Bodies);

        Assert.False(list.Defaulted);
        Assert.True(spot.Defaulted);
        Assert.False(wrapped.Defaulted);
        Assert.Equal(ThreeState.None, spot.Value.ThreeState);
        Assert.Equal(ThreeState.Optional, wrapped.Value.ThreeState);
    }
}
