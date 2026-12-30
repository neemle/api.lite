using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-40 AC5, AC8 and AC9: how the runner sees a peer's tree, what it does without one, and the handlers it writes
// under ApiLiteJson=stj.
[Trait("Layer", "Unit")]
public sealed class PeerTreeTests
{
    private static readonly string Body = PeerHosts.Host(
        "public sealed partial class Body { public string? Name { get; set; } }",
        PeerHosts.Action("Post", "Add", "Body body"), PeerHosts.Tool("Make", "Body body"));

    private static string Member(string directive) =>
        $"{directive}\nnamespace Wire {{ public sealed partial class Body {{ public string Added {{ get; set; }} }} }}";

    [Theory(DisplayName = "[APIL-40] a peer member without #nullable enable is read as oblivious, whatever the hint")]
    [InlineData("Peer.g.cs")]
    [InlineData("PeerMember")]
    public void A_peer_tree_is_generated(string hint)
    {
        using var work = new PeerWork();
        var peer = StandInPeer.Emitting(work, "peer", "Adding", Member(""), hint);
        var oblivious = work.Run(new RunnerInput(Body, Member("#nullable disable")));
        var annotated = work.Run(new RunnerInput(Body, Member("#nullable enable")));

        var read = work.Run(new RunnerInput(Body) { Peers = [peer] });

        Assert.NotEqual(annotated.Text, oblivious.Text);
        RunnerOutcome.Same(oblivious, read);
    }

    [Fact(DisplayName = "[APIL-40] no peer list, an empty one, a missing one and one without a generator give the "
                        + "output of reading off")]
    public void Without_a_peer_generator_nothing_changes()
    {
        using var work = new PeerWork();
        var library = StandInPeer.Library(work, "library", "Plain", "public class Plain { }");
        var off = work.Run(new RunnerInput(Body));

        foreach (var input in new[]
                 {
                     new RunnerInput(Body) { Peers = [] },
                     new RunnerInput(Body) { Peers = [library] },
                     new RunnerInput(Body) { PeerList = Path.Combine(work.Folder("none"), "absent.txt") },
                 })
            RunnerOutcome.Same(off, work.Run(input));
    }

    // Stands where an ApiLite generator stands and asks the compilation for every diagnostic, so the runner's options
    // of the syntax trees are asked for severities too.
    private sealed class Diagnosing : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(context.CompilationProvider, static (spc, compilation) =>
                spc.AddSource("Count.g.cs", "// " + compilation.GetDiagnostics()
                    .Count(d => d.Severity == DiagnosticSeverity.Error)));
    }

    [Fact(DisplayName = "[APIL-40] the compilation that holds a peer's tree answers for its diagnostics")]
    public void The_compilation_with_peer_trees_is_complete()
    {
        using var work = new PeerWork();
        var peer = StandInPeer.Emitting(work, "peer", "Constants", PeerHosts.Constants);

        var read = work.Run(new RunnerInput("class C { int n = Wire.Peer.N; Absent? a; }")
        {
            Peers = [peer],
            Generators = [new Diagnosing().AsSourceGenerator()],
        });

        Assert.Equal(0, read.Exit);
        Assert.Contains("// 1", read.Text);
    }

    [Fact(DisplayName = "[APIL-40] under ApiLiteJson=stj the runner writes each handler as a RequestDelegate (CS9144)")]
    public void Handlers_are_typed_under_stj()
    {
        const string context = """
            using System.Text.Json.Serialization;

            namespace Wire
            {
                [JsonSerializable(typeof(Row))]
                public partial class Context : JsonSerializerContext;
            }
            """;
        var host = PeerHosts.Host("", PeerHosts.Action("Get", "Find", "int value"));
        using var work = new PeerWork();

        var stj = work.Run(new RunnerInput(host, context) { Options = ["Nullable=enable", "ApiLiteJson=stj"] });
        var plain = work.Run(new RunnerInput(host, context));

        Assert.True(stj.Exit == 0, stj.Log);
        Assert.Contains("new global::Microsoft.AspNetCore.Http.RequestDelegate(", stj.Text);
        Assert.True(plain.Exit == 0, plain.Log);
        Assert.DoesNotContain("RequestDelegate", plain.Text);
    }
}
