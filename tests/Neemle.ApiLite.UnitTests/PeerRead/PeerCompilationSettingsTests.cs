using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-40: the compilation the other generators read carries the compiler's settings the runner is given.
[Trait("Layer", "Unit")]
public sealed class PeerCompilationSettingsTests
{
    private const string Reader = """
        var o = compilation.Options;
        var text = o.OptimizationLevel + "." + o.CheckOverflow + "." + o.Platform;
        spc.AddSource("Peer.g.cs",
            "namespace Wire { public static class Peer { public const string Settings = \"" + text + "\"; } }");
        """;

    [Theory(DisplayName = "[APIL-40] a peer reads the optimization level, overflow check and platform of the compiler")]
    [InlineData("", "Debug.False.AnyCpu")]
    [InlineData("Optimize=true", "Release.False.AnyCpu")]
    [InlineData("CheckForOverflowUnderflow=True", "Debug.True.AnyCpu")]
    [InlineData("PlatformTarget=x64", "Debug.False.X64")]
    [InlineData("PlatformTarget=AnyCPU", "Debug.False.AnyCpu")]
    [InlineData("PlatformTarget=", "Debug.False.AnyCpu")]
    public void A_peer_reads_the_compiler_settings(string setting, string expected)
    {
        using var work = new PeerWork();
        var peer = StandInPeer.Running(work, "peer", "Settings", Reader);
        var host = PeerHosts.Described("Peer.Settings", "string", false);
        var source = "namespace Wire { public static class Peer { public const string Settings = \""
            + expected + "\"; } }";
        var twin = work.Run(new RunnerInput(host, source));

        var read = work.Run(new RunnerInput(host)
        {
            Peers = [peer],
            Options = setting.Length == 0 ? ["Nullable=enable"] : ["Nullable=enable", setting],
        });

        Assert.True(twin.Exit == 0, twin.Log);
        Assert.True(read.Exit == 0, read.Log);
        Assert.Contains(expected, twin.Text);
        RunnerOutcome.SameFiles(twin, read);
    }
}
