using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Neemle.ApiLite.Runner;

internal sealed record ApiRun(
    GeneratorDriverRunResult Result, IReadOnlyList<(string Path, SourceText Text)> Files, Compilation Read)
{
    public bool Same(ApiRun other) =>
        Files.Select(f => (f.Path, f.Text.ToString()))
            .SequenceEqual(other.Files.Select(f => (f.Path, f.Text.ToString())));
}
