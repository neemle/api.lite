using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class WireShapeNumberTests
{
    private const string Types = """
        public class Base { [GrpcField(7)] public virtual string Code { get; set; } = ""; }
        public sealed class Derived : Base { public override string Code { get; set; } = ""; }
        public sealed record Positional(
            [GrpcField(3)] string First, [property: GrpcField(4)] string Second, string Third,
            [GrpcField("four")] int Named, [GrpcField] int Unstated);
        public record Parent([GrpcField(9)] int Inherited);
        public sealed record Child(int Inherited, string Own) : Parent(Inherited);
        public sealed class Built
        {
            public Built([GrpcField(11)] string name) => Name = name;
            public string Name { get; }
        }
        public sealed class Older { [JsonInclude, GrpcField(5)] public int Field; }
        public class Open
        {
            public virtual int Held { get; set; }
            public virtual string Kept { get; set; } = "";
        }
        public class Middle : Open { [GrpcField(14)] public override int Held { get; set; } = 1; }
        public sealed class Closed : Middle { private string Kept { get; set; } = ""; }
        public sealed class Chosen
        {
            [JsonConstructor] public Chosen() { }
            public Chosen([GrpcField(12)] string name) => Name = name;
            public string Name { get; set; } = "";
        }
        public sealed record Marked([GrpcField(13)] string Name)
        {
            [JsonConstructor] public Marked() : this("") { }
        }
        public sealed record Line(string Label);
        """;

    private const string Actions = """
        [Post("derived")] public Task<Outcome<Derived>> Derive(Derived body) => null!;
        [Post("positional")] public Task<Outcome<Positional>> Order(Positional body) => null!;
        [Post("child")] public Task<Outcome<Child>> Inherit(Child body) => null!;
        [Post("built")] public Task<Outcome<Built>> Build(Built body) => null!;
        [Post("closed")] public Task<Outcome<Closed>> Close(Closed body) => null!;
        [Post("chosen")] public Task<Outcome<Chosen>> Choose(Chosen body) => null!;
        [Post("marked")] public Task<Outcome<Marked>> Mark(Marked body) => null!;
        [Post("older")] public Task<Outcome<Older>> Old(Older body) => null!;
        [Post("line")] public Task<IResult> Pinned([GrpcField(2)] Line line) => null!;
        [Get("read/{id}")]
        public Task<Outcome<Line>> Find(
            [GrpcField(6)] Guid id, [GrpcField(8)] string? q, int page, [CurrentUser, GrpcField(10)] Guid user) =>
            null!;
        """;

    private static IEnumerable<string> Numbers(IEnumerable<WireShape.Message> messages, string name) =>
        WireFactsFixture.Single(messages, name).Members.Select(member => member.Name + "=" + member.Number);

    [Theory(DisplayName = "[APIL-268] AC2 a pinned number is read from the property, from what it overrides and from "
        + "the constructor parameter that declares or sets it, on both sides")]
    [InlineData("Derive", "Derived", "code=7")]
    [InlineData("Order", "Positional", "first=3 second=4 third= named= unstated=")]
    [InlineData("Inherit", "Child", "own= inherited=9")]
    [InlineData("Build", "Built", "name=11")]
    [InlineData("Choose", "Chosen", "name=")]
    [InlineData("Mark", "Marked", "name=13")]
    public void A_pinned_number_is_carried(string action, string type, string expected)
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), action);

        foreach (var messages in new[] { shape.Requests, shape.Results })
            Assert.Equal(expected.Split(' ').Order(), Numbers(messages, type).Order());
    }

    [Fact(DisplayName = "[APIL-268] AC2 the result of a type that overrides a property carries the override's number "
        + "and default, as the request does")]
    public void An_override_is_read_on_both_sides()
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Close");

        foreach (var messages in new[] { shape.Requests, shape.Results })
        {
            var closed = WireFactsFixture.Single(messages, "Closed");
            var held = WireFactsFixture.Member(closed, "held");
            Assert.Equal((14, true), (held.Number, held.Defaulted));
            Assert.Null(WireFactsFixture.Member(closed, "kept").Number);
        }
    }

    [Fact(DisplayName = "[APIL-268] AC2 a field, which only the System.Text.Json path has, carries its number")]
    public void A_field_carries_its_number()
    {
        var shape = WireShapeFixture.Read(
            WireFactsFixture.Compile(Types, Actions), "Old", ("ApiLiteJson", "stj"));

        Assert.Equal(["field=5"], Numbers(shape.Requests, "Older"));
    }

    [Fact(DisplayName = "[APIL-268] AC2 a body parameter carries its number, and route and query parameters are "
        + "listed with theirs; a parameter that is not sent is not")]
    public void Parameters_carry_their_numbers()
    {
        var compilation = WireFactsFixture.Compile(Types, Actions);

        var body = WireShapeFixture.Read(compilation, "Pinned");
        var sent = WireShapeFixture.Read(compilation, "Find");

        Assert.Equal(2, Assert.Single(body.Bodies).Number);
        Assert.Empty(body.Pins);
        Assert.Equal(["id=6", "q=8"], sent.Pins.Select(pin => pin.Name + "=" + pin.Number));
    }
}
