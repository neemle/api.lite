using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-40 AC2: a peer is given the additional files, the analyzer-config options (the build properties and the file
// metadata MSBuild writes there) and the interceptor namespaces the compiler gives it.
[Trait("Layer", "Unit")]
public sealed class PeerInputTests
{
    // Max is the text of the additional file, the build property, the file's metadata, the option of a source tree and
    // the length of the interceptor namespaces, each in its own decimal place.
    private const string Reader = """
        var values = context.AdditionalTextsProvider.Collect()
            .Combine(context.AnalyzerConfigOptionsProvider).Combine(context.CompilationProvider);
        context.RegisterSourceOutput(values, static (spc, input) =>
        {
            var ((files, options), compilation) = input;
            var file = files.Single(f => f.Path.EndsWith("limits.txt"));
            options.GlobalOptions.TryGetValue("build_property.PeerBase", out var property);
            options.GetOptions(file).TryGetValue("build_metadata.AdditionalFiles.Extra", out var metadata);
            var tree = compilation.SyntaxTrees.First();
            options.GetOptions(tree).TryGetValue("peer_key", out var ofTree);
            var features = tree.Options.Features;
            features.TryGetValue("InterceptorsNamespaces", out var namespaces);
            var max = file.GetText()!.ToString().Trim() + property + metadata + ofTree + (namespaces ?? "").Length;
            spc.AddSource("Peer.g.cs",
                "namespace Wire { public static class Peer { public const int Max = " + max + "; } }");
        });
        """;

    // The additional file, the analyzer config that carries the build property and the file's metadata, and the one
    // that sets an option on a source tree of the run to come.
    private static (string Limits, string Config, string Tree) Inputs(PeerWork work)
    {
        var folder = work.Folder("project");
        var limits = PeerWork.Write(folder, "limits.txt", "1\n");
        var config = PeerWork.Write(folder, "generated.editorconfig", $"""
            is_global = true
            build_property.PeerBase = 2

            [{limits}]
            build_metadata.AdditionalFiles.Extra = 3
            """);
        var tree = PeerWork.Write(folder, "trees.globalconfig", $"""
            is_global = true
            global_level = 100

            [{Path.Combine(work.Folder("run2"), "S0.cs")}]
            peer_key = 4
            """);
        return (limits, config, tree);
    }

    [Fact(DisplayName = "[APIL-40] a value built from an additional file, a build property and file metadata is read")]
    public void The_compiler_inputs_reach_the_peer()
    {
        using var work = new PeerWork();
        var peer = StandInPeer.Initializing(work, "peer", "Reader", Reader);
        var (limits, config, tree) = Inputs(work);
        var host = PeerHosts.Described("\"d\", MaxLength = Peer.Max", "string", false);
        var twin = work.Run(new RunnerInput(
            host, "namespace Wire { public static class Peer { public const int Max = 12345; } }"));

        var read = work.Run(new RunnerInput(host)
        {
            Peers = [peer],
            Additional = [limits, Path.Combine(work.Folder("project"), "absent.txt")],
            Configs = [config, tree],
            Options = ["Nullable=enable", "InterceptorsNamespaces=;Wire.;"],
        });

        Assert.True(twin.Exit == 0, twin.Log);
        Assert.Contains("12345", twin.Text);
        RunnerOutcome.Same(twin, read);
    }
}
