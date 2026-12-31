using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-40 AC4: each analyzer directory has its dependencies of its own, as in the compiler.
[Trait("Layer", "Unit")]
public sealed class PeerDependencyTests
{
    private static readonly string Host = PeerHosts.Host(
        "",
        PeerHosts.Action("Get", "First", "[ApiParam(PeerOne.V)] string value")
        + PeerHosts.Action("Get", "Second", "[ApiParam(PeerTwo.V)] string value"));

    private static string Value(string type, string value) =>
        $"namespace Wire {{ public static class {type} {{ public const string V = \"{value}\"; }} }}";

    // A peer that writes the value its dependency answers into a constant of the named type.
    private static string Peer(
        PeerWork work, string folder, string name, string type, (string Path, string Space) dependency) =>
        StandInPeer.Running(work, folder, name, $$"""
            spc.AddSource("{{type}}.g.cs", "namespace Wire { public static class {{type}} { public const string V = \""
                + {{dependency.Space}}.Marker.Value() + "\"; } }");
            """, dependency.Path);

    // A dependency assembly of this simple name with one method, in a namespace named after the assembly.
    private static (string Path, string Space) Dependency(PeerWork work, string folder, string name, string value) =>
        (StandInPeer.Library(
            work, folder, name,
            $"namespace {name} {{ public static class Marker {{ public static string Value() => \"{value}\"; }} }}"),
         name);

    // Out of process: the two dependencies share the simple name of an assembly the runner itself loads, which no
    // test process can hold beside it without breaking the references of other tests.
    [Fact(DisplayName = "[APIL-40] two peers with private dependencies of one simple name, the name of an assembly "
                        + "ApiLite loads, both work")]
    public void Private_dependencies_do_not_meet()
    {
        const string loaded = "Neemle.CSharpComposer";
        using var work = new PeerWork();
        var one = Peer(work, "one", "One", "PeerOne", Dependency(work, "one", loaded, "first"));
        var two = Peer(work, "two", "Two", "PeerTwo", Dependency(work, "two", loaded, "second"));
        var twin = work.Run(new RunnerInput(Host, Value("PeerOne", "first"), Value("PeerTwo", "second")));

        var read = work.Start(new RunnerInput(Host) { Peers = [one, two] });

        Assert.True(twin.Exit == 0, twin.Log);
        Assert.Equal(0, read.Lines("PRECOMPILE"));
        Assert.True(read.Exit == 0, read.Log);
        RunnerOutcome.SameFiles(twin, read);
    }

    [Fact(DisplayName = "[APIL-40] a dependency of the peer's own directory and one another analyzer path carries are "
                        + "found, for two peers of one folder")]
    public void A_dependency_is_found()
    {
        using var work = new PeerWork();
        var own = Dependency(work, "both", StandInPeer.Unique("Own"), "near");
        var shared = Dependency(work, "shared", StandInPeer.Unique("Shared"), "far");
        var one = Peer(work, "both", "One", "PeerOne", own);
        var two = Peer(work, "both", "Two", "PeerTwo", shared);
        var twin = work.Run(new RunnerInput(Host, Value("PeerOne", "near"), Value("PeerTwo", "far")));

        var read = work.Run(new RunnerInput(Host) { Peers = [shared.Path, one, two] });

        Assert.True(twin.Exit == 0, twin.Log);
        RunnerOutcome.Same(twin, read);
    }
}
