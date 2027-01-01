using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RequestShapeClashTests
{
    private const string Types = """
        public sealed record Draft(string Id, string Q, string Title);
        public sealed record Line(string Label);
        public sealed record Cased([property: JsonPropertyName("ID")] string Upper);
        """;

    private const string Actions = """
        [Post("route/{id}")] public Task<Outcome<Line>> Route(Guid id, Draft draft) => null!;
        [Post("query")] public Task<Outcome<Line>> Query(string? q, Draft draft) => null!;
        [Post("two/{id}")] public Task<Outcome<Line>> Two(Guid id, string q, Draft draft) => null!;
        [Post("bodies")] public Task<Outcome<Line>> Bodies(Line line, List<int> label) => null!;
        [Post("cased/{id}")] public Task<Outcome<Line>> Case(Guid id, Cased cased) => null!;
        """;

    private static readonly CSharpCompilation Compilation = WireShapeFixture.Compile(Types, Actions);

    [Theory(DisplayName = "[APIL-269] AC3 two fields with one name give a reason that names both sources")]
    [InlineData("Route",
        "id: the route parameter 'id' and the member 'id' of the body parameter 'draft' give one name")]
    [InlineData("Query",
        "q: the query parameter 'q' and the member 'q' of the body parameter 'draft' give one name")]
    [InlineData("Bodies",
        "label: the member 'label' of the body parameter 'line' and the body parameter 'label' give one name")]
    public void A_clash_is_reported(string action, string reason)
    {
        var shape = RequestShapeFixture.Read(Compilation, action);

        Assert.Equal([reason], shape.Reasons.AsEnumerable());
    }

    [Fact(DisplayName = "[APIL-269] AC3 each name that clashes has its own reason, and both fields stay")]
    public void Each_clash_is_reported_once()
    {
        var shape = RequestShapeFixture.Read(Compilation, "Two");

        Assert.Equal(
            ["id", "q"], shape.Reasons.Select(reason => reason[..reason.IndexOf(':', StringComparison.Ordinal)]));
        Assert.Equal(
            ["id Route id", "q Query q", "id Body id", "q Body q", "title Body title"],
            RequestShapeFixture.Spelt(shape));
    }

    [Fact(DisplayName = "[APIL-269] AC3 names that differ in case are two names")]
    public void Case_makes_another_name()
    {
        var shape = RequestShapeFixture.Read(Compilation, "Case");

        Assert.Equal(["id Route id", "ID Body ID"], RequestShapeFixture.Spelt(shape));
        Assert.Empty(shape.Reasons);
    }
}
