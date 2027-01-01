using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ProtocolFixture;

namespace Neemle.ApiLite.Tests;

// QA probes of APIL-236, on a throwaway branch: never merged.
[Trait("Layer", "Unit")]
public sealed class Apil236QaProbeTests
{
    private const string Controller = """
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        """;

    private const string Rest = """
        [ApiController("orders")]
        public sealed class OrdersController
        {
            [Get("one")] public Task<Outcome<string>> Read() => Task.FromResult(Outcome<string>.Ok("a"));
        }
        """;

    private static IReadOnlyList<ISourceGenerator> WithoutProtocols() =>
        [.. Neemle.ApiLite.Runner.Runner.DefaultGenerators()
            .Where(g => g.GetGeneratorType() != typeof(ProtocolGenerator))];

    public static TheoryData<string, string> Unmarked => new()
    {
        { "plain", Controller + "namespace Shop {\n" + Rest + "\n}" },
        { "stray method in a block namespace", Controller
            + "namespace Shop {\n" + Rest + "\n[System.Obsolete] public void Stray() { }\n}" },
        { "stray method in a file scoped namespace", Controller
            + "namespace Shop;\n" + Rest + "\n[System.Obsolete] public void Stray() { }" },
        { "stray method at the top of a file", Controller + "[System.Obsolete] public void Stray() { }\n"
            + "namespace Shop {\n" + Rest + "\n}" },
        { "local function of top level statements", Controller
            + "[System.Obsolete] static void Stray() { }\nStray();\nnamespace Shop {\n" + Rest + "\n}" },
        { "extension block", Controller + "namespace Shop {\n" + Rest
            + "\npublic static class E { extension(string s) { [System.Obsolete] public int N() => s.Length; } }\n}" },
        { "duplicate method", Controller + "namespace Shop {\n" + Rest
            + "\npublic class D { [System.Obsolete] public void A() { } [System.Obsolete] public void A() { } }\n}" },
        { "unknown attribute named Grpc with no declaration", Controller + "namespace Shop {\n" + Rest
            + "\npublic class U { [Grpc] public void A() { } }\n}" },
        { "partial method declared twice", Controller + "namespace Shop {\n" + Rest
            + "\npublic partial class P { [System.Obsolete] partial void A(); partial void A() { } "
            + "partial void A() { } }\n}" },
    };

    [Theory(DisplayName = "[APIL-236 QA] an unmarked build: the runner gives what it gives without the protocols")]
    [MemberData(nameof(Unmarked))]
    public void The_runner_is_unchanged_without_a_marker(string shape, string source)
    {
        using var work = new PeerWork();

        var twin = work.Run(new RunnerInput(source) { Generators = WithoutProtocols() });
        var run = work.Run(new RunnerInput(source));

        Assert.True(twin.Exit == run.Exit && twin.Log == run.Log, shape + "\n" + twin.Log + "\n---\n" + run.Log);
        RunnerOutcome.SameFiles(twin, run);
        Console.WriteLine($"QA unmarked '{shape}': exit {run.Exit}, {run.Files.Count} files");
    }

    [Theory(DisplayName = "[APIL-236 QA] a marker and a verb on different parts of a partial method are one action")]
    [InlineData("[Grpc] public partial Task<Outcome<string>> Read();",
        "[Get(\"one\")] public partial Task<Outcome<string>> Read() => null!;", 0)]
    [InlineData("[Get(\"one\")] public partial Task<Outcome<string>> Read();",
        "[Grpc] public partial Task<Outcome<string>> Read() => null!;", 0)]
    [InlineData("[Grpc] public partial Task<Outcome<string>> Read();",
        "public partial Task<Outcome<string>> Read() => null!;", 1)]
    [InlineData("public partial Task<Outcome<string>> Read();",
        "[Grpc] public partial Task<Outcome<string>> Read() => null!;", 1)]
    public void A_partial_method_is_one_action(string definition, string implementation, int refusals)
    {
        var source = Source(
            "[ApiController(\"orders\")]\npublic sealed partial class OrdersController\n{\n" + definition
            + "\n}\npublic sealed partial class OrdersController\n{\n" + implementation + "\n}");

        var compilation = Compile(source);
        var outcome = Run(compilation);

        Assert.Equal(refusals, outcome.Diagnostics.Count());
        Assert.All(outcome.Diagnostics, d => Assert.Equal("APILITE069", d.Id));
        Assert.True(ProtocolGenerator.Marks(compilation));
    }

    private static string Peer(PeerWork work, string text) =>
        StandInPeer.Emitting(work, StandInPeer.Unique("folder"), "Binding", text);

    private static readonly string Aliased = Orders(
        "[Rpc] [Get(\"one\")] public Task<Outcome<string>> Read() => Task.FromResult(Outcome<string>.Ok(\"a\"));");

    [Fact(DisplayName = "[APIL-236 QA F4] a marker a real peer generator's alias binds is PRECOMPILE002")]
    public void A_peer_bound_marker_counts()
    {
        using var work = new PeerWork();
        var peer = Peer(work, "global using Rpc = Neemle.ApiLite.GrpcAttribute;");

        var run = work.Run(new RunnerInput(Aliased, Markers) { Peers = [peer] });

        Console.WriteLine("QA F4 alias: " + run.Log);
        Assert.Equal(1, run.Exit);
        Assert.Equal(1, run.Lines("error PRECOMPILE002: generator Neemle.ApiLite.Generator.ProtocolGenerator"));
        Assert.Empty(run.Files);
    }

    [Fact(DisplayName = "[APIL-236 QA F4] the same alias to an unrelated attribute owes nothing")]
    public void A_peer_alias_to_another_attribute_owes_nothing()
    {
        using var work = new PeerWork();
        var peer = Peer(work, "global using Rpc = System.ObsoleteAttribute;");

        var run = work.Run(new RunnerInput(Aliased, Markers) { Peers = [peer] });

        Console.WriteLine("QA F4 control: " + run.Log);
        Assert.Equal(0, run.Exit);
        Assert.Equal(0, run.Lines("PRECOMPILE002"));
    }

    [Fact(DisplayName = "[APIL-236 QA] a marker only a peer's file declares and applies is judged like a source one")]
    public void A_peer_written_marked_method_is_judged()
    {
        using var work = new PeerWork();
        var peer = Peer(work, "namespace Shop { public partial class Extra { "
            + "[Neemle.ApiLite.Grpc] public void A() { } } }");

        var run = work.Run(new RunnerInput(Controller + "namespace Shop {\n" + Rest + "\n}", Markers)
            { Peers = [peer] });

        Console.WriteLine("QA peer marked: " + run.Log);
        Assert.Equal(1, run.Exit);
        Assert.Equal(1, run.Lines("error APILITE069"));
    }
}
