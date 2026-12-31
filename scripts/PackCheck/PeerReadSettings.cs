using static PackCheck.ConsumerKit;
using static PackCheck.PeerReadKit;

namespace PackCheck;

// CONSUMER PR (APIL-40): in a Release build with overflow checks and a platform of its own, a peer reads the settings
// the compiler has (CONSUMER_PR_SETTINGS). The oracle is the twin.
internal static class PeerReadSettings
{
    const string Properties = "<ApiLitePreCompile>true</ApiLitePreCompile>"
        + "<CheckForOverflowUnderflow>true</CheckForOverflowUnderflow><PlatformTarget>x64</PlatformTarget>";

    // 100, plus 1 for Release, 2 for overflow checks and 4 for x64.
    const string Reader = """
        context.RegisterSourceOutput(context.CompilationProvider, static (spc, compilation) =>
        {
            var o = compilation.Options;
            var max = 100 + (o.OptimizationLevel == OptimizationLevel.Release ? 1 : 0) + (o.CheckOverflow ? 2 : 0)
                + (o.Platform == Platform.X64 ? 4 : 0);
            spc.AddSource("Peer.g.cs",
                "namespace Supplied { public static class Texts { public const int N = " + max + "; } }");
        });
        """;

    internal static void Settings(ConsumerContext ctx)
    {
        if (Peer(ctx, "Settings", PeerReadSources.Generator(Reader), ctx.Roslyn) is not { } peer) return;
        var twin = Project(ctx, "pr-settings-twin", Properties, "",
            ("Host.cs", PeerReadSources.LimitHost), ("Supplied.cs", PeerReadSources.Constant(107)));
        var read = Project(ctx, "pr-settings", Properties, Analyzer(peer), ("Host.cs", PeerReadSources.LimitHost));
        Expect(ctx.Failures, "PR the twin of the compiler's settings", Build(twin, ctx.Cache), true);
        Expect(ctx.Failures, "PR a peer reads the compiler's settings", Build(read, ctx.Cache), true);
        SameFiles(ctx.Failures, "CONSUMER_PR_SETTINGS", twin, read);
    }

    // The SDK builds deterministically unless the project says otherwise; 31 then, 41 when a peer is told it does not.
    const string DeterminismReader = """
        context.RegisterSourceOutput(context.CompilationProvider, static (spc, compilation) =>
        {
            var max = compilation.Options.Deterministic ? 31 : 41;
            spc.AddSource("Peer.g.cs",
                "namespace Supplied { public static class Texts { public const int N = " + max + "; } }");
        });
        """;

    internal static void Determinism(ConsumerContext ctx)
    {
        var source = PeerReadSources.Generator(DeterminismReader);
        if (Peer(ctx, "Determinism", source, ctx.Roslyn) is not { } peer) return;
        const string on = "<ApiLitePreCompile>true</ApiLitePreCompile>";
        var twin = Project(ctx, "pr-determinism-twin", on, "",
            ("Host.cs", PeerReadSources.LimitHost), ("Supplied.cs", PeerReadSources.Constant(31)));
        var read = Project(ctx, "pr-determinism", on, Analyzer(peer), ("Host.cs", PeerReadSources.LimitHost));
        Expect(ctx.Failures, "PR the twin of a deterministic build", Build(twin, ctx.Cache), true);
        Expect(ctx.Failures, "PR a peer in a deterministic build", Build(read, ctx.Cache), true);
        SameFiles(ctx.Failures, "CONSUMER_PR_SETTINGS", twin, read);
    }
}
