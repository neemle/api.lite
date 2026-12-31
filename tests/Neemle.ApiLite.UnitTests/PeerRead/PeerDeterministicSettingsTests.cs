// Provenance: APIL-40, FULL, round 2.
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PeerDeterministicSettingsTests
{
    [Fact]
    public void Deterministic_compilation_is_visible_to_peer()
    {
        using var work = new PeerWork();

        var peer = StandInPeer.Running(work, "peer", "Deterministic", """
            var max = compilation.Options.Deterministic ? 31 : 41;
            spc.AddSource("Peer.g.cs",
                "namespace Wire { public static class Peer { public const int Max = "
                + max + "; } }");
            """);

        var host = PeerHosts.Described(
            "\"d\", MaxLength = Peer.Max", "string", false);
        var twin = work.Run(new RunnerInput(
            host,
            "namespace Wire { public static class Peer { public const int Max = 31; } }"));

        var read = work.Run(new RunnerInput(host)
        {
            Peers = [peer],
            Options = ["Nullable=enable", "Deterministic=true"],
        });

        Assert.True(twin.Exit == 0, twin.Log);
        Assert.True(read.Exit == 0, read.Log);
        Assert.NotEmpty(twin.Files);
        RunnerOutcome.SameFiles(twin, read);
    }
}
