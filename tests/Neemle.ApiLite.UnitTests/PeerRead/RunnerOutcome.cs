using Xunit;

namespace Neemle.ApiLite.Tests;

// What one run of the runner gave: its exit code, what it printed (with the run's folder written as <run>) and the
// files of its output directory.
internal sealed record RunnerOutcome(int Exit, string Log, SortedDictionary<string, string> Files)
{
    public string Text => string.Concat(Files.Values);

    public int Lines(string code) => Log.Split('\n').Count(l => l.Contains(code, StringComparison.Ordinal));

    // The same exit code, the same printed lines and the same files with the same text.
    public static void Same(RunnerOutcome twin, RunnerOutcome run)
    {
        Assert.Equal(twin.Log, run.Log);
        Assert.Equal(twin.Exit, run.Exit);
        SameFiles(twin, run);
    }

    public static void SameFiles(RunnerOutcome twin, RunnerOutcome run)
    {
        Assert.Equal(twin.Files.Keys, run.Files.Keys);
        foreach (var (name, text) in twin.Files) Assert.Equal(text, run.Files[name]);
    }
}
