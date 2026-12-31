using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class WireShapeReasonTests
{
    private const string Types = """
        public sealed record Keys(Dictionary<int, string> ByNumber);
        public sealed record Faced(IComparable Thing);
        public sealed record Raw(byte[] Blob);
        public sealed record Sets(HashSet<string> Tags);
        public sealed class Locked
        {
            private Locked() { }
            public string Label { get; set; } = "";
        }
        public sealed record Holds(Locked Inner);
        public sealed class Half { public string Hidden { private get; set; } = ""; }
        public sealed class Sink
        {
            public string Drain { set { } }
            public string Veiled { private get; set; } = "";
        }
        public sealed class Twice
        {
            [System.Text.Json.Serialization.JsonIgnore] public string A { get; set; } = "";
            [JsonPropertyName("a")] public string B { get; set; } = "";
            [JsonPropertyName("a")] public string C { get; set; } = "";
        }
        public sealed class Handled
        {
            [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] public int Count { get; set; }
        }
        public sealed record Mixed(Dictionary<int, string> ByNumber, Locked Inner);
        [Flags] public enum Marks { One = 1, Two = 2 }
        public sealed record Marked(Marks Set);
        public sealed record Cased(string Name, [property: JsonPropertyName("Name")] string Other);
        """;

    private const string Actions = """
        [Post("open")] public Task<Outcome<List<T>>> Open<T>(T body) => null!;
        [Post("keys")] public Task<IResult> Keyed(Keys keys) => null!;
        [Post("faced")] public Task<IResult> Interfaced(Faced faced) => null!;
        [Post("raw")] public Task<IResult> Bytes(Raw raw) => null!;
        [Post("sets")] public Task<IResult> Unread(Sets sets) => null!;
        [Post("holds")] public Task<IResult> Unbuilt(Holds holds) => null!;
        [Post("half")] public Task<IResult> Unfetched(Half half) => null!;
        [Get("sink")] public Task<Outcome<Sink>> Unwritten() => null!;
        [Get("twice")] public Task<Outcome<Twice>> Doubled() => null!;
        [Post("marked")] public Task<IResult> Flagged(Marked marked) => null!;
        [Post("cased")] public Task<IResult> Spelled(Cased cased) => null!;
        [Post("handled")] public Task<IResult> Numbered(Handled handled) => null!;
        [Post("mixed")] public Task<IResult> Mixing(Mixed mixed) => null!;
        """;

    private static readonly CSharpCompilation Compilation = WireShapeFixture.Compile(Types, Actions);

    [Fact(DisplayName = "[APIL-222] AC4 an open generic is told at each place it stands")]
    public void An_open_generic_is_a_reason()
    {
        var shape = WireShapeFixture.Read(Compilation, "Open");

        Assert.Equal(
            ["body: 'T' is an open generic parameter", "result[]: 'T' is an open generic parameter"],
            shape.Reasons.AsEnumerable());
        Assert.Equal("[refused]", WireShapeFixture.Spelt(shape.Result!));
    }

    [Theory(DisplayName = "[APIL-222] AC4 a dictionary with a non-string key and a type with no JSON shape are told "
        + "with the path to the member")]
    [InlineData("Keyed", "keys.byNumber: the keys of a dictionary must be strings")]
    [InlineData("Interfaced", "faced.thing: 'System.IComparable' has no JSON shape REST reads")]
    public void A_type_with_no_shape_is_a_reason(string action, string reason) =>
        Assert.Equal([reason], WireShapeFixture.Read(Compilation, action).Reasons.AsEnumerable());

    [Theory(DisplayName = "[APIL-222] AC4 a type REST's codec cannot read or write is told with the codec's own text "
        + "and the path to it")]
    [InlineData("Bytes", "raw.blob: ", "base64")]
    [InlineData("Unread", "sets.tags: ", "framework type")]
    [InlineData("Unbuilt", "holds.inner: ", "no public constructor")]
    [InlineData("Unfetched", "half: ", "setter and no public getter")]
    [InlineData("Unwritten", "result: ", "setter and no public getter")]
    [InlineData("Doubled", "result: ", "two members named 'a'")]
    [InlineData("Numbered", "handled: ", "JsonNumberHandlingAttribute")]
    public void A_type_the_codec_refuses_is_a_reason(string action, string path, string why)
    {
        var reason = Assert.Single(WireShapeFixture.Read(Compilation, action).Reasons);

        Assert.StartsWith(path, reason, StringComparison.Ordinal);
        Assert.Contains(why, reason, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-222] AC4 a refusal the walk makes does not hide what the codec refuses elsewhere")]
    public void Every_undescribable_member_is_told()
    {
        var reasons = WireShapeFixture.Read(Compilation, "Mixing").Reasons;

        Assert.Equal(2, reasons.Count);
        Assert.Equal("mixed.byNumber: the keys of a dictionary must be strings", reasons[0]);
        Assert.StartsWith("mixed.inner: ", reasons[1], StringComparison.Ordinal);
        Assert.Contains("no public constructor", reasons[1], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-222] AC2 a result lists no property the codec has no public getter to write")]
    public void A_property_with_no_public_getter_is_not_written() =>
        Assert.Empty(Assert.Single(WireShapeFixture.Read(Compilation, "Unwritten").Results).Members);

    [Theory(DisplayName = "[APIL-222] AC4 the codec is asked under the naming and the enum style the build states")]
    [InlineData("Flagged", "JsonLiteEnumStyle", "String", "marked.set: ")]
    [InlineData("Spelled", "JsonLiteNaming", "AsDeclared", "cased: ")]
    public void The_codec_is_asked_under_the_builds_settings(string action, string name, string value, string path)
    {
        Assert.Empty(WireShapeFixture.Read(Compilation, action).Reasons);

        var reason = Assert.Single(WireShapeFixture.Read(Compilation, action, (name, value)).Reasons);

        Assert.StartsWith(path, reason, StringComparison.Ordinal);
    }
}
