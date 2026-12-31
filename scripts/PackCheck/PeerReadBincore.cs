using static PackCheck.ConsumerKit;
using static PackCheck.PeerReadKit;

namespace PackCheck;

// CONSUMER PR (APIL-40): an MSBuild whose compiler folder has no bincore, as Visual Studio's has none. The runner
// takes the .NET SDK's compiler, so a peer built for a newer one than the package's is read and no generator is
// refused (CONSUMER_PR_BINCORE). The oracle is the twin.
internal static class PeerReadBincore
{
    const string On = "<ApiLitePreCompile>true</ApiLitePreCompile>";

    // A compiler newer than the package's Microsoft.CodeAnalysis.CSharp that the CI SDK's compiler still loads.
    const string NewerCompiler = "4.14.0";

    // RoslynTargetsPath names a folder without bincore while the runner is started, and is restored after.
    const string Hidden = "<Project>"
        + "<Target Name=\"PackCheckHideBincore\" BeforeTargets=\"ApiLitePreCompile\"><PropertyGroup>"
        + "<PackCheckRoslyn>$(RoslynTargetsPath)</PackCheckRoslyn>"
        + "<RoslynTargetsPath>$(MSBuildProjectDirectory)/no-roslyn</RoslynTargetsPath></PropertyGroup></Target>"
        + "<Target Name=\"PackCheckShowBincore\" AfterTargets=\"ApiLitePreCompile\"><PropertyGroup>"
        + "<RoslynTargetsPath>$(PackCheckRoslyn)</RoslynTargetsPath></PropertyGroup></Target></Project>";

    internal static void Hides(ConsumerContext ctx)
    {
        var constant = PeerReadSources.Constant(4);
        if (Peer(ctx, "Bincore", PeerReadSources.Emitting(constant), NewerCompiler) is not { } peer) return;
        var twin = Project(ctx, "pr-bincore-twin", On, "",
            ("Host.cs", PeerReadSources.LimitHost), ("Supplied.cs", constant));
        var read = Project(ctx, "pr-bincore", On, Analyzer(peer), ("Host.cs", PeerReadSources.LimitHost),
            ("Directory.Build.targets", Hidden));
        Expect(ctx.Failures, "PR the twin without bincore", Build(twin, ctx.Cache), true);
        var actual = Build(read, ctx.Cache);
        Expect(ctx.Failures, "PR a newer peer without bincore", actual, true);
        SameFiles(ctx.Failures, "CONSUMER_PR_BINCORE", twin, read);
        if (Count(actual, "PRECOMPILE010") != 0)
            ctx.Failures.Add("CONSUMER_PR_BINCORE a generator was refused:\n" + Tail(actual.Output));
    }
}
