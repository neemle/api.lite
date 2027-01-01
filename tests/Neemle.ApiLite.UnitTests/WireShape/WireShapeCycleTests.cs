using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class WireShapeCycleTests
{
    private const string Types = """
        public sealed record Chain(string Name, Chain? Next);
        public sealed record Nest(List<Nest> Kids);
        public sealed record Left(Right? Right);
        public sealed record Right(Left? Left);
        public sealed record Box<T>(T Value);
        public sealed record Grow<T>(Grow<List<T>>? Next);
        public sealed record Two<TFirst, TSecond>(int Size);
        public sealed record Split<T>(Split<Two<T, T>>? Next);
        public interface INode : IEnumerable<INode> { }
        public sealed record Tree(INode Root);
        public interface IBag : IReadOnlyDictionary<string, IBag> { }
        public sealed record Sack(IBag Root);
        public sealed class Outer<T>
        {
            public sealed class Inner { public Outer<Two<T, T>>.Inner? Next { get; set; } }
        }
        """;

    private const string Actions = """
        [Post("chain")] public Task<Outcome<Chain>> Chained(Chain chain) => null!;
        [Post("nest")] public Task<IResult> Nested(Nest nest) => null!;
        [Post("left")] public Task<IResult> Mutual(Left left) => null!;
        [Post("box")] public Task<IResult> Boxed(Box<Box<int>> box) => null!;
        [Post("grow")] public Task<IResult> Grown(Grow<int> grow) => null!;
        [Post("split")] public Task<IResult> Doubled(Split<int> split) => null!;
        [Post("outer")] public Task<IResult> Contained(Outer<int>.Inner inner) => null!;
        [Post("tree")] public Task<IResult> Enumerated(Tree tree) => null!;
        [Post("sack")] public Task<IResult> Mapped(Sack sack) => null!;
        """;

    [Theory(DisplayName = "[APIL-222] AC3 a type that contains itself, directly or through another, is described once "
        + "and referred to after that")]
    [InlineData("Chained", "Chain: name=string, next=@Chain")]
    [InlineData("Nested", "Nest: kids=[@Nest]")]
    [InlineData("Mutual", "Left: right=@Right|Right: left=@Left")]
    [InlineData("Boxed", "Box<Box<int>>: value=@Box<int>|Box<int>: value=int")]
    public void A_cycle_ends_the_walk(string action, string messages)
    {
        var shape = WireShapeFixture.Read(WireShapeFixture.Compile(Types, Actions), action);

        Assert.Equal(messages.Split('|'), WireShapeFixture.Spelt(shape.Requests));
        Assert.Empty(shape.Reasons);
    }

    [Theory(DisplayName = "[APIL-222] AC3 a generic that nests itself with a growing argument ends with a reason")]
    [InlineData("Grown", "grow.next.next.", "types are nested more than 64 deep")]
    [InlineData("Doubled", "split.next.next.", "a type of more than 256 parts")]
    [InlineData("Contained", "inner.next.next.", "a type of more than 256 parts")]
    public void A_growing_generic_ends_the_walk(string action, string path, string why)
    {
        var shape = WireShapeFixture.Read(WireShapeFixture.Compile(Types, Actions), action);

        var reason = Assert.Single(shape.Reasons);
        Assert.StartsWith(path, reason, StringComparison.Ordinal);
        Assert.Contains(why, reason, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-222] AC3 a list or a map that holds itself counts toward the depth and ends with a "
        + "reason")]
    [InlineData("Enumerated", "tree.root", "[]")]
    [InlineData("Mapped", "sack.root", "{}")]
    public void A_collection_of_itself_ends_the_walk(string action, string member, string step)
    {
        var shape = WireShapeFixture.Read(WireShapeFixture.Compile(Types, Actions), action);

        Assert.Equal(
            member + string.Concat(Enumerable.Repeat(step, OpenApiBodySchema.MaxDepth - 1))
            + ": types are nested more than 64 deep",
            Assert.Single(shape.Reasons));
    }

    [Fact(DisplayName = "[APIL-222] AC3 more types than the OpenAPI document describes end with a reason")]
    public void Too_many_types_end_the_walk()
    {
        var count = OpenApiBodySchema.MaxTypes;
        var types = string.Concat(Enumerable.Range(0, count).Select(i => $"public sealed class C{i} {{ }}\n"))
            + "public sealed class Big\n{\n"
            + string.Concat(Enumerable.Range(0, count).Select(i => $"public C{i}? P{i} {{ get; set; }}\n"))
            + "}";

        var shape = WireShapeFixture.Read(
            WireShapeFixture.Compile(types, "[Post(\"big\")] public Task<IResult> Take(Big big) => null!;"), "Take");

        Assert.Equal(count, shape.Requests.Count);
        Assert.Equal("big.p" + (count - 1) + ": more than 2000 types are reached", Assert.Single(shape.Reasons));
    }
}
