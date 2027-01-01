using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class WireShapeNullabilityTests
{
    private const string Types = """
        public sealed record Line(string Label);
        public sealed record Holder<T>(T Value);
        public sealed record Nulls(
            int Plain, int? Maybe, string Text, string? Note, Line? One, List<int?> Numbers, List<string?>? Names,
            Dictionary<string, Line?> ByKey, string?[] Tags, List<List<string?>?> Grid, Optional<int?> Picked,
            Optional<string> Held, ConfiguredFieldMap Fields);
        public sealed record Closed(Holder<string> Strict, Holder<string?> Loose, Holder<Line> Deep);
        """;

    private const string Actions = """
        [Post("nulls")] public Task<Outcome<Nulls>> Take(Nulls body) => null!;
        [Post("maybe")] public Task<Outcome<Nulls?>> Maybe(Nulls? body) => null!;
        [Post("closed")] public Task<Outcome<Closed>> Close(Closed body) => null!;
        """;

    // "?" where a null is allowed, then the same for what the value holds.
    private static string Spelt(WireShape.Value value) =>
        (value.Nullable ? "?" : "") + (value.Element is { } held ? "<" + Spelt(held) + ">" : "");

    [Fact(DisplayName = "[APIL-268] AC1 a member says whether it, its elements and its map values may be null, on both "
        + "sides")]
    public void Nullability_is_carried_at_every_level()
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Take");

        string[] expected =
        [
            "plain:", "maybe:?", "text:", "note:?", "one:?", "numbers:<?>", "names:?<?>", "byKey:<?>", "tags:<?>",
            "grid:<?<?>>", "picked:?", "held:", "fields:<?>",
        ];
        foreach (var messages in new[] { shape.Requests, shape.Results })
            Assert.Equal(
                expected,
                WireFactsFixture.Single(messages, "Nulls").Members.Select(m => m.Name + ":" + Spelt(m.Value)));
    }

    [Fact(DisplayName = "[APIL-268] AC1 a body and a result say whether they may be null")]
    public void The_roots_say_it_too()
    {
        var compilation = WireFactsFixture.Compile(Types, Actions);

        var strict = WireShapeFixture.Read(compilation, "Take");
        var loose = WireShapeFixture.Read(compilation, "Maybe");

        Assert.False(Assert.Single(strict.Bodies).Value.Nullable);
        Assert.False(strict.Result!.Nullable);
        Assert.True(Assert.Single(loose.Bodies).Value.Nullable);
        Assert.True(loose.Result!.Nullable);
    }

    [Fact(DisplayName = "[APIL-268] AC1 a generic closed over a nullable reference type is described apart from the "
        + "same one closed over the type, under the same name")]
    public void A_nullable_argument_keeps_its_own_description()
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Close");

        var holders = shape.Requests.Where(message => message.Name == "Holder").ToArray();

        Assert.Equal(
            [false, true, false], holders.Select(holder => Assert.Single(holder.Members).Value.Nullable));
        Assert.Equal(3, holders.Select(holder => holder.Id).Distinct().Count());
        var closed = WireFactsFixture.Single(shape.Requests, "Closed");
        Assert.Equal(holders.Select(holder => holder.Id), closed.Members.Select(member => member.Value.Type));
    }
}
