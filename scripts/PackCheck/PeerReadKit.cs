using static PackCheck.ConsumerKit;

namespace PackCheck;

// What the peer-read arms (APIL-40) share: a stand-in peer generator built in its own folder, a consumer that uses it,
// and the pre-compile runner's files of a consumer.
internal static class PeerReadKit
{
    internal const string PreCompile = "-p:ApiLitePreCompile=true";
    internal const string ReadOff = "-p:ApiLitePreCompileReadPeers=false";

    // The peer assembly <name>.dll, built against the given compiler version; null after the failure is recorded.
    internal static string? Peer(ConsumerContext ctx, string name, string source, string compiler)
    {
        var dir = Consumer(ctx, "pr-peer-" + name);
        File.Delete(Path.Combine(dir, "Consumer.csproj"));
        File.Delete(Path.Combine(dir, "Probe.cs"));
        File.WriteAllText(
            Path.Combine(dir, name + ".csproj"), PeerReadSources.PeerProject.Replace("__ROSLYN__", compiler));
        File.WriteAllText(Path.Combine(dir, "Generator.cs"), source);
        var built = Build(dir, ctx.Cache);
        var assembly = Path.Combine(dir, "bin", "Release", "netstandard2.0", name + ".dll");
        if (built.Exit == 0 && File.Exists(assembly)) return assembly;
        ctx.Failures.Add($"CONSUMER_PR_PEER {name}: the stand-in peer did not build (exit {built.Exit}):\n"
            + Tail(built.Output));
        return null;
    }

    // A consumer of the package with these sources, and a Directory.Build.props that holds the items and properties.
    internal static string Project(
        ConsumerContext ctx, string name, string properties, string items, params (string File, string Text)[] files)
    {
        var dir = Consumer(ctx, name);
        foreach (var (file, text) in files) File.WriteAllText(Path.Combine(dir, file), text);
        File.WriteAllText(Path.Combine(dir, "Directory.Build.props"),
            $"<Project><PropertyGroup>{properties}</PropertyGroup><ItemGroup>{items}</ItemGroup></Project>");
        return dir;
    }

    internal static string Analyzer(params string[] assemblies) =>
        string.Concat(assemblies.Select(a => $"<Analyzer Include=\"{a}\" />"));

    internal static string GeneratedDirectory(string dir)
    {
        var obj = Path.Combine(dir, "obj");
        var found = Directory.Exists(obj)
            ? Directory.GetDirectories(obj, "Neemle.ApiLite.Generator", SearchOption.AllDirectories)
                .FirstOrDefault(d => Path.GetFileName(Path.GetDirectoryName(d)) == "generated")
            : null;
        return found ?? Path.Combine(obj, "no-runner-output");
    }

    // The files the runner wrote, by path below its output directory.
    internal static SortedDictionary<string, string> RunnerFiles(string dir)
    {
        var root = GeneratedDirectory(dir);
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(root)) return files;
        foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            files[Path.GetRelativePath(root, file).Replace('\\', '/')] = File.ReadAllText(file);
        return files;
    }

    // The files two consumers' runners wrote differ in nothing, and there are some.
    internal static void SameFiles(List<string> failures, string code, string expected, string actual)
    {
        var want = RunnerFiles(expected);
        var got = RunnerFiles(actual);
        if (want.Count == 0) failures.Add($"{code} the runner wrote no file to compare with");
        foreach (var name in want.Keys.Union(got.Keys).Order(StringComparer.Ordinal))
            if (want.GetValueOrDefault(name) != got.GetValueOrDefault(name))
                failures.Add($"{code} {name} differs ({(want.ContainsKey(name) ? "expected" : "not expected")}, "
                    + $"{(got.ContainsKey(name) ? "written" : "not written")})");
    }

    // The distinct diagnostics of a build as "kind code", sorted.
    internal static string Codes((int Exit, string Output) run) =>
        string.Join("; ", Diagnostics(run.Output).Select(d => d.Kind + " " + d.Code + " " + d.File)
            .Order(StringComparer.Ordinal));

    internal static int Count((int Exit, string Output) run, string code) =>
        Diagnostics(run.Output).Count(d => d.Code == code);
}
