using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class WireShapeTests
{
    private const string Types = """
        public enum Color { Red, Green }
        public sealed record Line(string Label, int Count);
        public sealed record Owner(Line Main, List<Line> Others);
        public sealed record Draft(
            string Title, Owner Owner, Dictionary<string, Line> ByKey, Line[] Extra, Color Shade, Guid? Key,
            DateTime When, List<List<int>> Grid, IReadOnlyDictionary<string, Color?> Shades);
        public sealed record Card(Owner Owner, string Zed, string Alpha);

        public sealed record Named(
            string Kept,
            [property: System.Text.Json.Serialization.JsonIgnore] string? Dropped,
            [property: WireIgnore] string? Wired,
            [property: JsonLiteIgnore] string? Lite,
            [property: JsonPropertyName("renamed_to")] string Was,
            [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Maybe)
        {
            public int Computed => 1;
            public string Fixed { get; private set; } = "";
        }
        """;

    private const string Actions = """
        [Post("draft/{id}")]
        public Task<Outcome<Card>> Save(
            Guid id, string? q, [CurrentUser] Guid user, CancellationToken token, Draft draft) => null!;

        [Post("named")]
        public Task<Outcome<Named>> Echo(Named named) => null!;

        [Get("none")]
        public Task<IResult> Nothing() => null!;
        """;

    private static readonly CSharpCompilation Compilation = WireShapeFixture.Compile(Types, Actions);

    [Fact(DisplayName = "[APIL-222] AC1 the body is described on the read side, every nested type once, types in the "
        + "order they are first met and members in wire order")]
    public void The_body_types_are_described()
    {
        var shape = WireShapeFixture.Read(Compilation, "Save");

        var body = Assert.Single(shape.Bodies);
        Assert.Equal(("draft", "@Draft"), (body.Name, WireShapeFixture.Spelt(body.Value)));
        Assert.Equal(
            [
                "Draft: title=string, owner=@Owner, byKey={@Line}, extra=[@Line], shade=enum Color, key=Guid, "
                + "when=DateTime, grid=[[int]], shades={enum Color}",
                "Owner: main=@Line, others=[@Line]",
                "Line: label=string, count=int",
            ],
            WireShapeFixture.Spelt(shape.Requests));
        Assert.Empty(shape.Reasons);
    }

    [Fact(DisplayName = "[APIL-222] AC1 the result type is described on the write side, apart from the body")]
    public void The_result_types_are_described()
    {
        var shape = WireShapeFixture.Read(Compilation, "Save");

        Assert.Equal("@Card", WireShapeFixture.Spelt(shape.Result!));
        Assert.Equal(
            [
                "Card: owner=@Owner, zed=string, alpha=string",
                "Owner: main=@Line, others=[@Line]",
                "Line: label=string, count=int",
            ],
            WireShapeFixture.Spelt(shape.Results));
    }

    [Fact(DisplayName = "[APIL-222] AC1 an action with no body and no outcome has nothing to describe")]
    public void An_action_without_types_is_empty()
    {
        var shape = WireShapeFixture.Read(Compilation, "Nothing");

        Assert.Empty(shape.Bodies);
        Assert.Empty(shape.Requests);
        Assert.Null(shape.Result);
        Assert.Empty(shape.Results);
        Assert.Empty(shape.Reasons);
    }

    [Fact(DisplayName = "[APIL-222] AC2 an ignored member is on neither side, a request lists what REST reads and a "
        + "result what the codec writes, each under its wire name")]
    public void The_members_follow_the_rules_of_their_side()
    {
        var shape = WireShapeFixture.Read(Compilation, "Echo");

        Assert.Equal(["Named: kept=string, renamed_to=string, maybe=string"], WireShapeFixture.Spelt(shape.Requests));
        Assert.Equal(
            ["Named: kept=string, renamed_to=string, maybe=string, computed=int, fixed=string"],
            WireShapeFixture.Spelt(shape.Results));
        Assert.Empty(shape.Reasons);
    }
}
