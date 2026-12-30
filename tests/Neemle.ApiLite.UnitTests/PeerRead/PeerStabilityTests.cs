using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-40 AC3: a peer sees ApiLite's files in the compiler, so what it adds is read from the run that sees them.
[Trait("Layer", "Unit")]
public sealed class PeerStabilityTests
{
    private const string Seen = """
        var endpoints = string.Concat(compilation.SyntaxTrees
            .Where(t => t.FilePath.EndsWith("ApiLite.Endpoints.g.cs")).Select(t => t.ToString()));
        """;

    private static string Max(string value) =>
        $"namespace Wire {{ public static class Peer {{ public const int Max = {value}; }} }}";

    private static readonly string Host = PeerHosts.Described("\"d\", MaxLength = Peer.Max", "string", false);

    [Fact(DisplayName = "[APIL-40] a peer that reads ApiLite's output: the value the compiler will have is read")]
    public void The_value_the_compiler_shows_is_read()
    {
        using var work = new PeerWork();
        var peer = StandInPeer.Running(work, "peer", "Watching", Seen + """
            var max = endpoints.Length == 0 ? "7" : "3";
            spc.AddSource("Peer.g.cs", "namespace Wire { public static class Peer { public const int Max = "
                + max + "; } }");
            """);
        var twin = work.Run(new RunnerInput(Host, Max("3")));

        var read = work.Run(new RunnerInput(Host) { Peers = [peer] });

        Assert.True(twin.Exit == 0, twin.Log);
        RunnerOutcome.Same(twin, read);
    }

    [Fact(DisplayName = "[APIL-40] a peer whose text changes without changing ApiLite's output settles")]
    public void A_change_ApiLite_does_not_read_settles()
    {
        using var work = new PeerWork();
        var peer = StandInPeer.Running(work, "peer", "Noting", Seen + """
            var language = ((Microsoft.CodeAnalysis.CSharp.CSharpCompilation)compilation).LanguageVersion;
            spc.AddSource("Note.g.cs", "// " + language + " " + endpoints.Length);
            spc.AddSource("Peer.g.cs", "namespace Wire { public static class Peer { public const int Max = 3; } }");
            """);
        var twin = work.Run(new RunnerInput(Host, Max("3")));

        var read = work.Run(new RunnerInput(Host) { Peers = [peer] });

        RunnerOutcome.Same(twin, read);
    }

    [Fact(DisplayName = "[APIL-40] a peer that never settles is one PRECOMPILE012 and the output is that of reading "
                        + "off")]
    public void A_peer_that_never_settles_is_not_read()
    {
        using var work = new PeerWork();
        var peer = StandInPeer.Running(work, "peer", "Flipping", Seen + """
            var max = endpoints.Contains("> 31") ? "41" : "31";
            spc.AddSource("Peer.g.cs", "namespace Wire { public static class Peer { public const int Max = "
                + max + "; } }");
            """);
        var off = work.Run(new RunnerInput(Host));

        var read = work.Run(new RunnerInput(Host) { Peers = [peer] });

        Assert.Equal(0, read.Exit);
        Assert.Equal(1, read.Lines("warning PRECOMPILE012"));
        RunnerOutcome.SameFiles(off, read);
    }
}
