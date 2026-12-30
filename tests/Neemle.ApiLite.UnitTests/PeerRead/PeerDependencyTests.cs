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
    private static string Peer(PeerWork work, string folder, string name, string type, string dependency) =>
        StandInPeer.Running(work, folder, name, $$"""
            spc.AddSource("{{type}}.g.cs", "namespace Wire { public static class {{type}} { public const string V = \""
                + Neemle.CSharpComposer.Marker.Value() + "\"; } }");
            """, dependency);

    // A dependency named as an assembly ApiLite itself loads, with nothing of it but this method.
    private static string Dependency(PeerWork work, string folder, string value) => StandInPeer.Library(
        work, folder, "Neemle.CSharpComposer",
        $"namespace Neemle.CSharpComposer {{ public static class Marker {{ public static string Value() => "
        + $"\"{value}\"; }} }}");

    [Fact(DisplayName = "[APIL-40] two peers with private dependencies of one simple name, the name of an assembly "
                        + "ApiLite loads, both work")]
    public void Private_dependencies_do_not_meet()
    {
        using var work = new PeerWork();
        var one = Peer(work, "one", "One", "PeerOne", Dependency(work, "one", "first"));
        var two = Peer(work, "two", "Two", "PeerTwo", Dependency(work, "two", "second"));
        var twin = work.Run(new RunnerInput(Host, Value("PeerOne", "first"), Value("PeerTwo", "second")));

        var read = work.Run(new RunnerInput(Host) { Peers = [one, two] });

        Assert.True(twin.Exit == 0, twin.Log);
        RunnerOutcome.Same(twin, read);
    }

    [Fact(DisplayName = "[APIL-40] a dependency another analyzer path carries is found, for two peers of one folder")]
    public void A_dependency_of_another_analyzer_directory_is_found()
    {
        using var work = new PeerWork();
        var dependency = Dependency(work, "shared", "same");
        var one = Peer(work, "both", "One", "PeerOne", dependency);
        var two = Peer(work, "both", "Two", "PeerTwo", dependency);
        var twin = work.Run(new RunnerInput(Host, Value("PeerOne", "same"), Value("PeerTwo", "same")));

        var read = work.Run(new RunnerInput(Host) { Peers = [dependency, one, two] });

        Assert.True(twin.Exit == 0, twin.Log);
        RunnerOutcome.Same(twin, read);
    }
}
