using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-40: one temporary folder of a test, the stand-in peers compiled into it and the runs of the runner over it.
// Only the runs' folders are removed: a peer the runner loaded stays loaded in the test process, and other tests take a
// reference to the file of every loaded assembly, so the peers stay on disk and have names of their own.
internal sealed class PeerWork : IDisposable
{
    private static readonly string Platform = string.Join(
        "\n",
        ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));

    private readonly string root = Directory.CreateTempSubdirectory("apilite-peer-read-").FullName;
    private int runs;

    public void Dispose()
    {
        foreach (var run in Directory.GetDirectories(root, "run*")) Directory.Delete(run, true);
    }

    public string Folder(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;

    public static string Write(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    public RunnerOutcome Run(RunnerInput input)
    {
        var (dir, args) = Arguments(input);
        var writer = new StringWriter();
        var exit = Neemle.ApiLite.Runner.Runner.Execute(args, input.Generators, writer);
        return Outcome(dir, exit, writer.ToString());
    }

    // The built runner as the target starts it: what it loads stays out of the test process.
    public RunnerOutcome Start(RunnerInput input)
    {
        var (dir, args) = Arguments(input);
        var start = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in args.Prepend(BuiltRunner())) start.ArgumentList.Add(argument);
        using var process = BoundedProcess.Start(start, "the runner");
        Assert.True(process.WaitForExit(), "the runner timed out");
        return Outcome(dir, process.ExitCode, process.Output);
    }

    private static string BuiltRunner()
    {
        var release = AppContext.BaseDirectory.Contains("Release", StringComparison.Ordinal);
        return LibraryTree.Path(
            "src", "Neemle.ApiLite.Runner", "bin", release ? "Release" : "Debug", "net10.0",
            "Neemle.ApiLite.Runner.dll");
    }

    private (string Dir, string[] Args) Arguments(RunnerInput input)
    {
        var dir = Folder("run" + ++runs);
        var sources = input.Sources.Select((text, i) => Write(dir, $"S{i}.cs", text)).ToList();
        string[] args =
        [
            Path.Combine(dir, "out"), Write(dir, "sources.txt", string.Join("\n", sources)),
            Write(dir, "refs.txt", Platform), .. input.Options, .. PeerArguments(dir, input),
        ];
        return (dir, args);
    }

    private static RunnerOutcome Outcome(string dir, int exit, string printed) =>
        new(exit, printed.Replace("\r\n", "\n").Replace(dir, "<run>"), Files(Path.Combine(dir, "out")));

    private static IEnumerable<string> PeerArguments(string dir, RunnerInput input)
    {
        if (input.PeerList is { } given) return ["peers:" + given];
        if (input.Peers is not { } peers) return [];
        var lines = peers.Select(p => "analyzer=" + p)
            .Concat(input.Additional.Select(p => "additional=" + p))
            .Concat(input.Configs.Select(p => "config=" + p));
        return ["peers:" + Write(dir, "peers.txt", string.Join("\n", lines))];
    }

    private static SortedDictionary<string, string> Files(string outDir)
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(outDir)) return files;
        foreach (var file in Directory.GetFiles(outDir, "*", SearchOption.AllDirectories))
            files[Path.GetRelativePath(outDir, file)] = File.ReadAllText(file);
        return files;
    }
}
