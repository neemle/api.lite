using static PackCheck.ConsumerKit;
using static PackCheck.PeerReadKit;

namespace PackCheck;

// CONSUMER PR (APIL-40), the packed package under ApiLitePreCompile with a stand-in peer: every value of P1 to P5 and
// an added member (CONSUMER_PR_VALUES), P6 (CONSUMER_PR_P6) and a peer built against a newer compiler than the
// package's (CONSUMER_PR_NEWER). The oracle of each is the twin: the same project with the peer's text written in
// source and no such peer.
internal static class PeerReadValues
{
    const string Wire = "<ApiLitePreCompile>true</ApiLitePreCompile>"
        + "<JsonLiteNameAttributes>PackConsumer.Values.WireAttribute</JsonLiteNameAttributes>";
    const string On = "<ApiLitePreCompile>true</ApiLitePreCompile>";

    // A compiler newer than the package's Microsoft.CodeAnalysis.CSharp that the CI SDK's compiler still loads.
    const string NewerCompiler = "4.14.0";

    internal static void Values(ConsumerContext ctx)
    {
        if (Peer(ctx, "Values", PeerReadSources.Emitting(PeerReadSources.Supplied), ctx.Roslyn) is not { } peer) return;
        var twin = Project(ctx, "pr-values-twin", Wire, "",
            ("Host.cs", PeerReadSources.Values), ("Supplied.cs", PeerReadSources.Supplied));
        var read = Project(ctx, "pr-values", Wire, Analyzer(peer), ("Host.cs", PeerReadSources.Values));
        var expected = Build(twin, ctx.Cache);
        var actual = Build(read, ctx.Cache);
        Expect(ctx.Failures, "PR the twin with the values in source", expected, true);
        Expect(ctx.Failures, "PR a peer supplies the values and a member", actual, true);
        SameFiles(ctx.Failures, "CONSUMER_PR_VALUES", twin, read);
        SameCodes(ctx.Failures, "CONSUMER_PR_VALUES", expected, actual);
    }

    internal static void Disagreeing(ConsumerContext ctx)
    {
        if (Peer(ctx, "Stated", PeerReadSources.Emitting(PeerReadSources.Supplied), ctx.Roslyn) is not { } peer) return;
        var twin = Project(ctx, "pr-stated-twin", On, "",
            ("Host.cs", PeerReadSources.Disagreeing), ("Supplied.cs", PeerReadSources.Supplied));
        var read = Project(ctx, "pr-stated", On, Analyzer(peer), ("Host.cs", PeerReadSources.Disagreeing));
        var expected = Build(twin, ctx.Cache);
        var actual = Build(read, ctx.Cache);
        Expect(ctx.Failures, "PR the twin with a disagreeing constant", expected, false);
        Expect(ctx.Failures, "PR a peer supplies a disagreeing constant", actual, false);
        if (Count(expected, "APILITE013") != 1 || Count(actual, "APILITE013") != 1)
            ctx.Failures.Add($"CONSUMER_PR_P6 APILITE013 reported {Count(expected, "APILITE013")} time(s) in the twin "
                + $"and {Count(actual, "APILITE013")} with the peer, expected once each:\n" + Tail(actual.Output));
    }

    internal static void Newer(ConsumerContext ctx)
    {
        var constant = PeerReadSources.Constant(4);
        if (Peer(ctx, "Newer", PeerReadSources.Emitting(constant), NewerCompiler) is not { } peer) return;
        var twin = Project(ctx, "pr-newer-twin", On, "",
            ("Host.cs", PeerReadSources.LimitHost), ("Supplied.cs", constant));
        var read = Project(ctx, "pr-newer", On, Analyzer(peer), ("Host.cs", PeerReadSources.LimitHost));
        Expect(ctx.Failures, "PR the twin of a newer peer", Build(twin, ctx.Cache), true);
        var actual = Build(read, ctx.Cache);
        Expect(ctx.Failures, "PR a peer built against a newer compiler", actual, true);
        SameFiles(ctx.Failures, "CONSUMER_PR_NEWER", twin, read);
        if (Count(actual, "PRECOMPILE010") != 0)
            ctx.Failures.Add("CONSUMER_PR_NEWER the newer peer was not loaded:\n" + Tail(actual.Output));
    }

    static void SameCodes(
        List<string> failures, string code, (int Exit, string Output) expected, (int Exit, string Output) actual)
    {
        if (Codes(expected) != Codes(actual))
            failures.Add($"{code} the twin reports [{Codes(expected)}], with the peer [{Codes(actual)}]");
    }
}
