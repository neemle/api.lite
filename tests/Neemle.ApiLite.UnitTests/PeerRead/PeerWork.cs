namespace Neemle.ApiLite.Tests;

// APIL-40: one temporary folder of a test, the stand-in peers compiled into it and the runs of Runner.Execute over it.
internal sealed class PeerWork : IDisposable
{
    private static readonly string Platform = string.Join(
        "\n",
        ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));

    private readonly string root = Directory.CreateTempSubdirectory("apilite-peer-read-").FullName;
    private int runs;

    public void Dispose() => Directory.Delete(root, true);

    public string Folder(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;

    public static string Write(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    public RunnerOutcome Run(RunnerInput input)
    {
        var dir = Folder("run" + ++runs);
        var sources = input.Sources.Select((text, i) => Write(dir, $"S{i}.cs", text)).ToList();
        var outDir = Path.Combine(dir, "out");
        string[] args =
        [
            outDir, Write(dir, "sources.txt", string.Join("\n", sources)), Write(dir, "refs.txt", Platform),
            .. input.Options, .. PeerArguments(dir, input),
        ];
        var writer = new StringWriter();
        var exit = Neemle.ApiLite.Runner.Runner.Execute(args, input.Generators, writer);
        var log = writer.ToString().Replace("\r\n", "\n").Replace(dir, "<run>");
        return new RunnerOutcome(exit, log, Files(outDir));
    }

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
