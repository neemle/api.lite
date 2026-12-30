using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-40 AC1: a value or a member a peer generator supplies gives the runner's output of the same text in source.
[Trait("Layer", "Unit")]
public sealed class PeerValueTests
{
    private static (RunnerOutcome Twin, RunnerOutcome Read) Pair(
        string host, string supplied, params string[] options)
    {
        using var work = new PeerWork();
        var peer = StandInPeer.Emitting(work, "peer", "Constants", supplied);
        string[] all = ["Nullable=enable", .. options];
        var twin = work.Run(new RunnerInput(host, supplied) { Options = all });
        var read = work.Run(new RunnerInput(host) { Options = all, Peers = [peer] });
        return (twin, read);
    }

    private static void Equal(string host, string supplied, params string[] options)
    {
        var (twin, read) = Pair(host, supplied, options);

        Assert.True(twin.Exit == 0, twin.Log);
        Assert.NotEmpty(twin.Files);
        RunnerOutcome.Same(twin, read);
    }

    [Theory(DisplayName = "[APIL-40] P1 an [ApiParam] argument that is a peer constant or type is read as in source")]
    [InlineData("Peer.A", "string")]
    [InlineData("\"d\", MinLength = Peer.N", "string")]
    [InlineData("\"d\", MaxLength = Peer.N", "string")]
    [InlineData("\"d\", Minimum = Peer.N", "int")]
    [InlineData("\"d\", Maximum = Peer.N", "int")]
    [InlineData("\"d\", Format = Peer.Format", "string")]
    [InlineData("\"d\", Single = Peer.Yes", "IReadOnlyList<string>")]
    [InlineData("\"d\", ValuesFrom = typeof(Colors)", "string")]
    [InlineData("\"up to {Max}\", NumbersFrom = typeof(Peer.Limits)", "int")]
    public void An_argument_is_read(string arguments, string type) =>
        Equal(PeerHosts.Described(arguments, type, false), PeerHosts.Constants);

    // A constraint on a body member is refused in source; the oracle is that refusal, so no success is asked.
    [Theory(DisplayName = "[APIL-40] P1 and P2 on a body member: the peer's value gives the answer of the same text "
                          + "in source")]
    [InlineData("Peer.A", "string")]
    [InlineData("\"d\", MaxLength = Peer.N", "string")]
    [InlineData("\"d\", Minimum = Peer.N", "int")]
    [InlineData("\"d\", Format = Peer.Format", "string")]
    [InlineData("\"d\", Values = new[] { Peer.A, \"b\" }", "string")]
    public void A_body_member_argument_is_read(string arguments, string type)
    {
        var (twin, read) = Pair(PeerHosts.Described(arguments, type, true), PeerHosts.Constants);

        Assert.Equal(0, read.Lines("PRECOMPILE001"));
        RunnerOutcome.Same(twin, read);
    }

    [Fact(DisplayName = "[APIL-40] P2 [ApiParam] Values naming a peer constant is read and no generator throws")]
    public void Values_are_read()
    {
        var host = PeerHosts.Described("\"d\", Values = new[] { Peer.A, \"b\" }", "string", false);

        var (twin, read) = Pair(host, PeerHosts.Constants);

        Assert.True(twin.Exit == 0, twin.Log);
        Assert.Equal(0, read.Lines("PRECOMPILE001"));
        RunnerOutcome.Same(twin, read);
    }

    [Fact(DisplayName = "[APIL-40] P3 a constructor default that is a peer constant is read")]
    public void A_constructor_default_is_read() => Equal(
        PeerHosts.Host(
            "public sealed record Body(string Name = Peer.A, int N = Peer.N);\n"
            + "public sealed record Shape(string Name = Peer.A, int N = Peer.N);",
            PeerHosts.Action("Post", "Add", "Body body"), PeerHosts.Tool("Make", "Shape shape")),
        PeerHosts.Constants);

    [Fact(DisplayName = "[APIL-40] P4 an enum member whose value is a peer constant is read")]
    public void An_enum_member_value_is_read() => Equal(
        PeerHosts.Host(
            "public enum Kind { Red = Peer.N, Blue }\n"
            + "public sealed record Body([property: OneOf(typeof(Kind))] string Color, Kind Value);",
            PeerHosts.Action("Get", "Find", "[ApiParam(\"d\", ValuesFrom = typeof(Kind))] string value")
            + PeerHosts.Action("Post", "Add", "Body body")),
        PeerHosts.Constants);

    [Fact(DisplayName = "[APIL-40] P5 a name attribute of JsonLiteNameAttributes with a peer constant names the "
                        + "member on the wire")]
    public void A_name_attribute_is_read() => Equal(
        PeerHosts.Host(
            "[AttributeUsage(AttributeTargets.Property)] public sealed class NameAttribute(string name) : Attribute;\n"
            + "public sealed class Body { [Name(Peer.A)] public string? Tag { get; set; } }",
            PeerHosts.Action("Post", "Add", "Body body")),
        PeerHosts.Constants, "JsonLiteNameAttributes=Wire.NameAttribute");

    [Fact(DisplayName = "[APIL-40] P6 a peer constant that disagrees with McpSchemaConst is APILITE013 as in source")]
    public void A_disagreeing_constant_is_reported()
    {
        var host = PeerHosts.Host(
            "public sealed class Envelope { [McpSchemaConst(\"x\")] public string Kind => Peer.A; }",
            PeerHosts.Action("Get", "Find", ""));

        var (twin, read) = Pair(host, PeerHosts.Constants);

        Assert.Equal(1, twin.Exit);
        Assert.Equal(1, twin.Lines("error APILITE013"));
        RunnerOutcome.Same(twin, read);
    }

    [Fact(DisplayName = "[APIL-40] a member a peer adds to a body is in the codec, the schemas and the validator")]
    public void An_added_member_is_read()
    {
        var host = PeerHosts.Host(
            "public sealed partial class Body { public string? Name { get; set; } }",
            PeerHosts.Action("Post", "Add", "Body body"), PeerHosts.Tool("Make", "Body body"));
        const string added = """
            namespace Wire
            {
                public sealed partial class Body
                {
                    [Neemle.ApiLite.Validation.Required] public int? Added { get; set; }
                }
            }
            """;

        Equal(host, added);
    }
}
