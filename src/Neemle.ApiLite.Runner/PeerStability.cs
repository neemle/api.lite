using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.ApiLite.Runner;

// The compiler will show the other generators the sources and ApiLite's files, and ApiLite has to have read what they
// add from that. So they run over the sources, then over the sources and ApiLite's files, until ApiLite's files stop
// changing.
internal static class PeerStability
{
    const int Reruns = 3;

    public static ApiRun Run(PeerDriver peers, CSharpCompilation sources, ApiPass api, TextWriter output)
    {
        var seen = peers.Run(sources);
        var result = api.Run(peers.With(sources, seen.Files));
        for (var rerun = 1; ; rerun++)
        {
            var next = peers.Run(peers.With(sources, result.Files));
            var again = next.Same(seen) ? result : api.Run(peers.With(sources, next.Files));
            var settled = again.Same(result);
            if (!settled && rerun < Reruns)
            {
                (seen, result) = (next, again);
                continue;
            }
            next.Report(output);
            if (settled) return again;
            output.WriteLine("ApiLiteRunner : warning PRECOMPILE012: the other generators' output and ApiLite's depend "
                + "on each other and do not settle; ApiLite reads none of the other generators' output.");
            return api.Run(sources);
        }
    }
}
