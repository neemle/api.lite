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
        // MUTANT M1: no stability run.
        var seen = peers.Run(sources);
        seen.Report(output);
        return api.Run(peers.With(sources, seen.Files));
    }
}
