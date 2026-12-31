namespace Neemle.ApiLite.Runner;

// The list the pre-compile target writes of what the compiler gives the project's generators: one "kind=path" line for
// each analyzer assembly, additional file and analyzer-config file.
internal sealed record PeerList(
    IReadOnlyList<string> Analyzers, IReadOnlyList<string> Additional, IReadOnlyList<string> Configs)
{
    public static PeerList Read(string file)
    {
        var lines = File.ReadAllLines(file);
        return new PeerList(Of(lines, "analyzer="), Of(lines, "additional="), Of(lines, "config="));
    }

    static List<string> Of(string[] lines, string kind) =>
        lines.Where(l => l.StartsWith(kind, StringComparison.Ordinal)).Select(l => l[kind.Length..])
            .Where(File.Exists).Distinct(StringComparer.Ordinal).ToList();
}
