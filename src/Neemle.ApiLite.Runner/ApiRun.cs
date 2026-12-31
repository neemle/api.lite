using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Neemle.ApiLite.Runner;

// What one run of the ApiLite generators gave: its result, the files it would write, by full path, and the compilation
// it read, which holds what the other generators added when they ran.
internal sealed record ApiRun(
    GeneratorDriverRunResult Result, IReadOnlyList<(string Path, SourceText Text)> Files, Compilation Read)
{
    public bool Same(ApiRun other) =>
        Files.Select(f => (f.Path, f.Text.ToString()))
            .SequenceEqual(other.Files.Select(f => (f.Path, f.Text.ToString())));
}
