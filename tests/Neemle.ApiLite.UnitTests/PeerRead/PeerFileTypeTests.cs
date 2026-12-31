using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-40: a peer may emit a file-scoped type that carries an ApiLite attribute. The runner reads it as it reads the
// same text written in source: the same files, whatever the real compile then says about them, and no crash.
[Trait("Layer", "Unit")]
public sealed class PeerFileTypeTests
{
    private const string Hidden = """
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Wire
        {
            [ApiController("hidden")]
            file sealed class Hidden
            {
                [Get("find")]
                public Task<Outcome<Row>> Find(int value) => throw new System.NotImplementedException();
            }
        }
        """;

    [Fact(DisplayName = "[APIL-40] a peer's file-scoped controller is read as the same source is, without a crash")]
    public void A_file_scoped_peer_type_reads_as_its_twin()
    {
        using var work = new PeerWork();
        var host = PeerHosts.Host("", PeerHosts.Action("Get", "Find", "int value"));
        var peer = StandInPeer.Emitting(work, "peer", "Hiding", Hidden);
        var off = work.Run(new RunnerInput(host));
        var twin = work.Run(new RunnerInput(host, Hidden));

        var read = work.Run(new RunnerInput(host) { Peers = [peer] });

        Assert.NotEqual(off.Text, twin.Text);
        Assert.Equal(twin.Exit, read.Exit);
        Assert.Equal(twin.Lines("APILITE"), read.Lines("APILITE"));
        RunnerOutcome.SameFiles(twin, read);
        Assert.DoesNotContain("Exception", read.Log);
    }
}
