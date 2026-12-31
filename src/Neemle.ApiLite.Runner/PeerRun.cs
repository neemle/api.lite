using Microsoft.CodeAnalysis.Text;

namespace Neemle.ApiLite.Runner;

// What one run of the other generators added, and which of them threw.
internal sealed record PeerRun(
    IReadOnlyList<(string Path, SourceText Text)> Files, IReadOnlyList<(string Generator, Exception Error)> Thrown)
{
    public bool Same(PeerRun other) =>
        Files.Select(f => (f.Path, f.Text.ToString()))
            .SequenceEqual(other.Files.Select(f => (f.Path, f.Text.ToString())));

    public void Report(TextWriter output)
    {
        foreach (var (generator, error) in Thrown)
            output.WriteLine($"ApiLiteRunner : warning PRECOMPILE011: generator {generator} threw "
                + $"{error.GetType().Name}: {RunReport.FirstLine(error.Message)}. ApiLite does not read what it adds.");
    }
}
