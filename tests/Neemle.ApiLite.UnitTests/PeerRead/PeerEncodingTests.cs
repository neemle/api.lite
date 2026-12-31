using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-40: a compile item has an encoding, as it has in the compiler, so a generator that writes with it is read.
[Trait("Layer", "Unit")]
public sealed class PeerEncodingTests
{
    private const string Constant = "namespace Wire { public static class Peer { public const int Max = 31; } }";

    [Fact(DisplayName = "[APIL-40] a peer that writes with the source tree's encoding is read")]
    public void A_peer_writes_with_the_encoding_of_a_compile_item()
    {
        using var work = new PeerWork();
        var peer = StandInPeer.Running(work, "peer", "Encoding", $"""
            spc.AddSource("Peer.g.cs", Microsoft.CodeAnalysis.Text.SourceText.From(
                {StandInPeer.Literal(Constant)}, compilation.SyntaxTrees.First().Encoding));
            """);
        var host = PeerHosts.Described("\"d\", MaxLength = Peer.Max", "string", false);
        var twin = work.Run(new RunnerInput(host, Constant));

        var read = work.Run(new RunnerInput(host) { Peers = [peer] });

        Assert.True(twin.Exit == 0, twin.Log);
        Assert.True(read.Exit == 0, read.Log);
        Assert.Equal(0, read.Lines("PRECOMPILE011"));
        RunnerOutcome.SameFiles(twin, read);
    }
}
