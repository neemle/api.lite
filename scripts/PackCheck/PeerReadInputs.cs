using static PackCheck.ConsumerKit;
using static PackCheck.PeerReadKit;

namespace PackCheck;

// CONSUMER PR (APIL-40): a peer reads an additional file, a build property and file metadata (CONSUMER_PR_INPUTS); its
// files are neither compiled nor written (CONSUMER_PR_COMPILE); a build again rewrites nothing, a changed additional
// file changes the output and two clean builds are equal (CONSUMER_PR_INCREMENTAL).
internal static class PeerReadInputs
{
    const string Properties = "<ApiLitePreCompile>true</ApiLitePreCompile><PeerBase>200</PeerBase>";

    internal static void Inputs(ConsumerContext ctx)
    {
        var source = PeerReadSources.Generator(PeerReadSources.InputsReader);
        if (Peer(ctx, "Inputs", source, ctx.Roslyn) is not { } peer) return;
        var read = Project(ctx, "pr-inputs", Properties, Items(peer),
            ("Host.cs", PeerReadSources.LimitHost), ("limits.txt", "4\n"));
        CompileList(read);
        var twin = Twin(ctx, "pr-inputs-twin", 234);
        var run = Build(read, ctx.Cache);
        Expect(ctx.Failures, "PR a peer reads the compiler's inputs", run, true);
        SameFiles(ctx.Failures, "CONSUMER_PR_INPUTS", twin, read);
        NotCompiled(ctx.Failures, read);
        Unchanged(ctx, read);
        Changed(ctx, read);
        CleanTwice(ctx, read);
    }

    static string Items(string peer) =>
        "<CompilerVisibleProperty Include=\"PeerBase\" />"
        + "<CompilerVisibleItemMetadata Include=\"AdditionalFiles\" MetadataName=\"Extra\" />"
        + "<AdditionalFiles Include=\"limits.txt\" Extra=\"30\" />" + Analyzer(peer);

    static string Twin(ConsumerContext ctx, string name, int value)
    {
        var twin = Project(ctx, name, Properties, "",
            ("Host.cs", PeerReadSources.LimitHost), ("Supplied.cs", PeerReadSources.Constant(value)));
        Expect(ctx.Failures, $"PR the twin with the value {value}", Build(twin, ctx.Cache), true);
        return twin;
    }

    static void CompileList(string dir) => File.WriteAllText(Path.Combine(dir, "Directory.Build.targets"),
        "<Project><Target Name=\"PackCheckCompileList\" AfterTargets=\"CoreCompile\">"
        + "<WriteLinesToFile File=\"$(MSBuildProjectDirectory)/compile.txt\" Lines=\"@(Compile->'%(FullPath)')\" "
        + "Overwrite=\"true\" /></Target></Project>");

    static void NotCompiled(List<string> failures, string dir)
    {
        var list = Path.Combine(dir, "compile.txt");
        var compiled = File.Exists(list) ? File.ReadAllLines(list) : [];
        if (compiled.Length == 0)
            failures.Add("CONSUMER_PR_COMPILE the list of compile items was not written");
        foreach (var item in compiled.Where(f => Path.GetFileName(f) == "Peer.g.cs" || f.Contains("apilite-peers")))
            failures.Add($"CONSUMER_PR_COMPILE a peer's file is a compile item: {item}");
        foreach (var name in RunnerFiles(dir).Keys.Where(k => k.EndsWith("Peer.g.cs", StringComparison.Ordinal)))
            failures.Add($"CONSUMER_PR_COMPILE a peer's file is in the runner's output directory: {name}");
    }

    static Dictionary<string, DateTime> Stamps(string dir) =>
        Directory.Exists(GeneratedDirectory(dir))
            ? Directory.GetFiles(GeneratedDirectory(dir), "*", SearchOption.AllDirectories)
                .ToDictionary(f => f, f => File.GetLastWriteTimeUtc(f))
            : new Dictionary<string, DateTime>();

    static void Unchanged(ConsumerContext ctx, string dir)
    {
        var before = Stamps(dir);
        Expect(ctx.Failures, "PR built again with nothing changed", Build(dir, ctx.Cache), true);
        var after = Stamps(dir);
        if (before.Count == 0 || before.Count != after.Count
            || before.Any(f => after.GetValueOrDefault(f.Key) != f.Value))
            ctx.Failures.Add("CONSUMER_PR_INCREMENTAL an unchanged build rewrote or removed a file of the runner");
    }

    static void Changed(ConsumerContext ctx, string dir)
    {
        File.WriteAllText(Path.Combine(dir, "limits.txt"), "5\n");
        var twin = Twin(ctx, "pr-changed-twin", 235);
        Expect(ctx.Failures, "PR built after the additional file changed", Build(dir, ctx.Cache), true);
        SameFiles(ctx.Failures, "CONSUMER_PR_INCREMENTAL", twin, dir);
    }

    static void CleanTwice(ConsumerContext ctx, string dir)
    {
        var first = Clean(ctx, dir);
        var second = Clean(ctx, dir);
        if (first.Count == 0 || !first.SequenceEqual(second))
            ctx.Failures.Add("CONSUMER_PR_INCREMENTAL two clean builds did not write the same files");
    }

    static SortedDictionary<string, string> Clean(ConsumerContext ctx, string dir)
    {
        foreach (var folder in new[] { "obj", "bin", "gen" })
            if (Directory.Exists(Path.Combine(dir, folder))) Directory.Delete(Path.Combine(dir, folder), true);
        Expect(ctx.Failures, "PR a clean build with a peer", Build(dir, ctx.Cache), true);
        return RunnerFiles(dir);
    }
}
