using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-40 AC4: a peer the runner cannot use is one warning, and the others are still read.
[Trait("Layer", "Unit")]
public sealed class PeerFailureTests
{
    private static readonly string Host = PeerHosts.Described("Peer.A", "string", false);

    private static RunnerOutcome Twin(PeerWork work)
    {
        var twin = work.Run(new RunnerInput(Host, PeerHosts.Constants));
        Assert.True(twin.Exit == 0, twin.Log);
        return twin;
    }

    // The values the host needs, and a diagnostic of the peer's own, which the compiler reports and the runner not.
    private static string Good(PeerWork work) => StandInPeer.Running(work, "good", "Good", $"""
        spc.ReportDiagnostic(Diagnostic.Create(new DiagnosticDescriptor(
            "PEERD1", "peer", "peer says", "Peer", DiagnosticSeverity.Error, true), Location.None));
        spc.AddSource("Peer.g.cs", {StandInPeer.Literal(PeerHosts.Constants)});
        """);

    [Fact(DisplayName = "[APIL-40] a peer that throws is one PRECOMPILE011; the others are read and no peer "
                        + "diagnostic is repeated")]
    public void A_throwing_peer_is_one_warning()
    {
        using var work = new PeerWork();
        var thrower = StandInPeer.Running(
            work, "bad", "Thrower", "throw new InvalidOperationException(\"boom\\nsecond line\");");
        var twin = Twin(work);

        var read = work.Run(new RunnerInput(Host) { Peers = [thrower, Good(work)] });

        Assert.Equal(0, read.Exit);
        Assert.Equal(1, read.Lines("warning PRECOMPILE011: generator ThrowerGenerator threw InvalidOperationException: "
                                   + "boom."));
        Assert.Equal(0, read.Lines("second line"));
        Assert.Equal(0, read.Lines("PEERD1"));
        RunnerOutcome.SameFiles(twin, read);
    }

    [Fact(DisplayName = "[APIL-40] a peer with a missing dependency and a file that is no assembly are one "
                        + "PRECOMPILE010 each")]
    public void A_peer_that_cannot_load_is_one_warning()
    {
        using var work = new PeerWork();
        var helper = StandInPeer.Library(work, "stubs", StandInPeer.Unique("Helper"), "public class Base { }");
        var orphan = StandInPeer.Library(work, "bad", StandInPeer.Unique("Orphan"), """
            using Microsoft.CodeAnalysis;

            [Generator]
            public sealed class OrphanGenerator : Base, IIncrementalGenerator
            {
                public void Initialize(IncrementalGeneratorInitializationContext context) { }
            }
            """, helper);
        File.Delete(helper);
        var broken = PeerWork.Write(work.Folder("broken"), "Broken.dll", "not an assembly");
        var twin = Twin(work);

        var read = work.Run(new RunnerInput(Host) { Peers = [orphan, broken, Good(work)] });

        Assert.Equal(0, read.Exit);
        Assert.Equal(1, read.Lines(Path.GetFileName(orphan) + "'"));
        Assert.Equal(1, read.Lines("Broken.dll'"));
        Assert.Equal(2, read.Lines("warning PRECOMPILE010"));
        RunnerOutcome.SameFiles(twin, read);
    }

    [Fact(DisplayName = "[APIL-40] a peer that needs a newer compiler than the runner has is one PRECOMPILE010")]
    public void A_peer_for_a_newer_compiler_is_one_warning()
    {
        using var work = new PeerWork();
        var compiler = StandInPeer.Library(work, "stubs", "Microsoft.CodeAnalysis", """
            [assembly: System.Reflection.AssemblyVersion("99.0.0.0")]

            namespace Microsoft.CodeAnalysis
            {
                public sealed class GeneratorAttribute : System.Attribute { }

                public interface IIncrementalGenerator { void Initialize(object context); }
            }
            """);
        var newer = StandInPeer.Library(work, "bad", StandInPeer.Unique("Newer"), """
            [Microsoft.CodeAnalysis.Generator]
            public sealed class NewerGenerator : Microsoft.CodeAnalysis.IIncrementalGenerator
            {
                public void Initialize(object context) { }
            }
            """, compiler);
        var twin = Twin(work);

        var read = work.Run(new RunnerInput(Host) { Peers = [newer, Good(work)] });

        Assert.Equal(0, read.Exit);
        Assert.Equal(1, read.Lines("warning PRECOMPILE010"));
        Assert.Equal(1, read.Lines("it needs compiler 99.0.0.0"));
        RunnerOutcome.SameFiles(twin, read);
    }

    [Fact(DisplayName = "[APIL-40] ApiLite's own generator assembly is not read as a peer")]
    public void The_own_assembly_is_left_out()
    {
        using var work = new PeerWork();
        var twin = Twin(work);
        var own = typeof(ApiGenerator).Assembly.Location;

        var read = work.Run(new RunnerInput(Host) { Peers = [own, Good(work)] });

        RunnerOutcome.Same(twin, read);
    }
}
