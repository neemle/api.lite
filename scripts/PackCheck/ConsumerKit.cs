using System.Text.RegularExpressions;

namespace PackCheck;

// The helpers every consumer arm shares: a consumer folder from the template, a build with its deadline, the checks of a
// build's result, the diagnostics and generated files of a consumer, and the analyzer-list probes.
internal static class ConsumerKit
{
    // THE per-build deadline, defined once for every PackCheck leaf (APIL-46): a consumer build that has not ended
    // after this many seconds is killed with its process tree, and the run fails with CONSUMER_BUILD_DEADLINE and the
    // consumer's letter (the first segment of its directory name). It guards against a hang, not against slowness.
    // Basis (APIL-41 baseline, recorded on that item): the whole of packcheck-package took about 33 s warm for the
    // eight builds of the matrix (about 5 s a build); the slowest whole integration stage seen on this shared, loaded
    // host was 113 s (QA of APIL-41). 300 s for ONE build is 2.7 times that whole stage and 60 times a warm build.
    const int ConsumerBuildDeadlineSeconds = 300;

    internal static (int Exit, string Output) Build(string dir, string cache, params string[] extra)
    {
        var run = ProcessRunner.Dotnet(
            dir,
            ["build", "-c", "Release", "-v", "q", "--nologo", "-p:UseSharedCompilation=false", "-nodeReuse:false",
                .. extra],
            TimeSpan.FromSeconds(ConsumerBuildDeadlineSeconds),
            ("NUGET_PACKAGES", cache));
        if (run.Exit != ProcessRunner.DeadlineExit) return run;
        var name = Path.GetFileName(dir);
        var letter = name.Split('-')[0].ToUpperInvariant();
        throw new ConsumerBuildDeadline($"CONSUMER_BUILD_DEADLINE {letter}: the build of consumer {name} did not end "
            + $"within {ConsumerBuildDeadlineSeconds} s and was killed:\n" + Tail(run.Output));
    }

    internal static void Expect(List<string> failures, string row, (int Exit, string Output) run, bool succeed)
    {
        if ((run.Exit == 0) != succeed) failures.Add($"CONSUMER {row}: build exit {run.Exit}\n" + Tail(run.Output));
        else Console.WriteLine($"  consumer {row}: build exit {run.Exit}");
    }

    internal static void Clean(List<string> failures, string code, string what, (int Exit, string Output) run)
    {
        var found = Diagnostics(run.Output);
        if (run.Exit != 0 || found.Count != 0)
            failures.Add($"{code} {what} did not leave the build clean "
                + $"(exit {run.Exit}, {found.Count} diagnostic(s)):\n" + Tail(run.Output));
        else Console.WriteLine($"  consumer I {what}: build clean");
    }

    internal static string Consumer(ConsumerContext ctx, string name, string assets = "")
    {
        var dir = Path.Combine(ctx.Work, name);
        Directory.CreateDirectory(dir);
        var template = File.ReadAllText(Path.Combine(ctx.Root, "tests", "PackConsumer", "Consumer.csproj.template"));
        File.WriteAllText(Path.Combine(dir, "Consumer.csproj"), template.Replace("__VERSION__", ctx.Version).Replace("__ASSETS__", assets));
        File.Copy(Path.Combine(ctx.Root, "tests", "PackConsumer", "Probe.cs"), Path.Combine(dir, "Probe.cs"));
        File.WriteAllText(Path.Combine(dir, "nuget.config"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><configuration><packageSources><clear />"
            + $"<add key=\"fresh\" value=\"{ctx.Feed}\" /><add key=\"jsonlite\" value=\"{Path.Combine(ctx.Root, "nuget-local")}\" /><add key=\"nuget.org\" value=\"https://api.nuget.org/v3/index.json\" />"
            + "</packageSources><packageSourceMapping><packageSource key=\"fresh\"><package pattern=\"Neemle.ApiLite\" /></packageSource>"
            + "<packageSource key=\"jsonlite\"><package pattern=\"Neemle.JsonLite\" /></packageSource>"
            + "<packageSource key=\"nuget.org\"><package pattern=\"*\" /></packageSource></packageSourceMapping></configuration>");
        return dir;
    }

    // The distinct diagnostics a build printed (the compiler's closing summary repeats each one): with a source
    // location, or without one (a tool's own, such as CSC : warning AD0001 for an analyzer that threw).
    internal static List<Diag> Diagnostics(string output)
    {
        var found = new List<Diag>();
        foreach (var text in output.Split('\n'))
        {
            var m = Regex.Match(
                text.TrimEnd('\r'),
                @"^(?:(?<file>.+?)\((?<line>\d+),(?<col>\d+)\)|(?<origin>.*?)) ?: (?<kind>warning|error) "
                + @"(?<code>[A-Za-z]+\d+): (?<text>.*?)(?: \[[^\]]*\])?$");
            if (!m.Success) continue;
            var located = m.Groups["file"].Success;
            found.Add(new Diag(
                Path.GetFileName(located ? m.Groups["file"].Value : m.Groups["origin"].Value.Trim()),
                located ? int.Parse(m.Groups["line"].Value) : 0, located ? int.Parse(m.Groups["col"].Value) : 0,
                m.Groups["kind"].Value, m.Groups["code"].Value, m.Groups["text"].Value));
        }
        return [.. found.Distinct()];
    }

    // The analyzers the compiler is given, written after CoreCompile (so after every target that adds or removes one)
    // by a target of the consumer's own Directory.Build.targets; with withoutComposer, the Composer analyzer path the
    // package adds is taken out again just before the compiler runs.
    internal static void AnalyzerProbe(string dir, bool withoutComposer)
    {
        var remove = withoutComposer
            ? "<Target Name=\"PackCheckNoComposer\" AfterTargets=\"ApiLiteComposerAnalyzer\" "
                + "BeforeTargets=\"CoreCompile\"><ItemGroup><Analyzer Remove=\"@(Analyzer)\" "
                + "Condition=\"'%(Analyzer.Filename)' == 'Neemle.CSharpComposer'\" /></ItemGroup></Target>"
            : "";
        File.WriteAllText(Path.Combine(dir, "Directory.Build.targets"),
            "<Project>" + remove + "<Target Name=\"PackCheckScopeProbe\" AfterTargets=\"ApiLiteAnalyzerScope\">"
            + "<WriteLinesToFile File=\"$(MSBuildProjectDirectory)/analyzers-scoped.txt\" "
            + "Lines=\"probe;@(Analyzer->'%(Filename)')\" Overwrite=\"true\" /></Target>"
            + "<Target Name=\"PackCheckAnalyzerProbe\" AfterTargets=\"CoreCompile\">"
            + "<WriteLinesToFile File=\"$(MSBuildProjectDirectory)/analyzers.txt\" "
            + "Lines=\"probe;@(Analyzer->'%(Filename)')\" Overwrite=\"true\" />"
            + "</Target></Project>");
    }

    // The list the compiler is given, as the package's own scope target leaves it (written whether or not the compiler
    // then succeeds), or null when the probe did not run.
    internal static string[]? ScopedAnalyzers(string dir)
    {
        var file = Path.Combine(dir, "analyzers-scoped.txt");
        return File.Exists(file)
            ? File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0 && l != "probe").ToArray()
            : null;
    }

    internal static string[] ProbedAnalyzers(string dir)
    {
        var file = Path.Combine(dir, "analyzers.txt");
        return File.Exists(file)
            ? File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0 && l != "probe").ToArray()
            : [];
    }

    internal static IEnumerable<string> Generated(string dir)
    {
        var gen = Path.Combine(dir, "gen");
        return Directory.Exists(gen)
            ? Directory.GetFiles(gen, "*.g.cs", SearchOption.AllDirectories).Where(f => f.Replace('\\', '/').Contains("/Neemle.ApiLite.Generator/", StringComparison.Ordinal))
            : [];
    }

    internal static string LibDirectory(string packageRoot)
    {
        var lib = Path.Combine(packageRoot, "lib");
        foreach (var tfm in new[] { "net10.0", "net9.0", "net8.0", "net7.0", "net6.0", "netstandard2.0" })
            if (Directory.Exists(Path.Combine(lib, tfm))) return Path.Combine(lib, tfm);
        return Path.Combine(lib, "missing");
    }

    internal static string? SdkCompilerDirectory(string work)
    {
        var list = ProcessRunner.Dotnet(work, ["--list-sdks"]);
        foreach (var line in list.Output.Split('\n').Reverse())
        {
            var m = Regex.Match(line, @"^(\S+) \[(.+)\]");
            if (!m.Success) continue;
            var dir = Path.Combine(m.Groups[2].Value, m.Groups[1].Value, "Roslyn", "bincore");
            if (File.Exists(Path.Combine(dir, "Microsoft.CodeAnalysis.CSharp.dll"))) return dir;
        }
        return null;
    }

    internal static string Tail(string text) => string.Join("\n", text.Split('\n').TakeLast(30));

    // Both types got the peer's tree: a clean build counts only when there was something to report.
    internal static void PeerRan(List<string> failures, string dir, string row)
    {
        var gen = Path.Combine(dir, "gen");
        var added = Directory.Exists(gen)
            ? Directory.GetFiles(gen, "Peer.*.g.cs", SearchOption.AllDirectories).Length
            : 0;
        if (added != 2)
            failures.Add($"CONSUMER_I_PEER {row}: the peer generator added {added} tree(s), expected 2");
    }

    // The emitted Schemas constant is the members of a JSON object as a C# string literal: decoded, the schema of the
    // type has a property of exactly this name and a required list of exactly this name.
    internal static bool SchemaRequiresOnly(string literal, string type, string member)
    {
        try
        {
            var json = "{" + Regex.Replace(literal, @"\\(.)", "$1") + "}";
            using var document = System.Text.Json.JsonDocument.Parse(json);
            var schema = document.RootElement.GetProperty(type);
            var required = schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToList();
            return schema.GetProperty("properties").TryGetProperty(member, out _)
                && required.SequenceEqual(new[] { member });
        }
        catch (Exception e) when (
            e is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }

    // The package's analyzer and generators are not in the build: the compiler's analyzer list lacks the package's
    // assembly, no APILITE031 and no analyzer failure (AD0001, CS8032, CS8034), no generated ApiLite file from the
    // compiler (gen/) or from the runner (obj/.../generated/), and the peer generator did run in it (its tree is
    // there), so the silence is not an empty build. The dir has been given AnalyzerProbe before its build.
    internal static void RuntimeOnlyClean(List<string> failures, string mode, string dir, (int Exit, string Output) run)
    {
        Expect(failures, $"J a peer generator is present, {mode}", run, true);
        foreach (var found in Diagnostics(run.Output)
                     .Where(x => x.Code is "APILITE031" or "AD0001" or "CS8032" or "CS8034"))
            failures.Add($"CONSUMER_J_RUNTIMEONLY {mode}: {found.Code} {found.Text}");
        if (ScopedAnalyzers(dir) is not { } scoped || scoped.Contains("Neemle.ApiLite.Generator"))
            failures.Add($"CONSUMER_J_RUNTIMEONLY {mode} left the package's analyzer assembly in the compiler's list, "
                + "or the list was not probed");
        var obj = Path.Combine(dir, "obj");
        var runnerFiles = Directory.Exists(obj)
            ? Directory.GetFiles(obj, "*.g.cs", SearchOption.AllDirectories).Where(f => f.Replace('\\', '/')
                .Contains("/generated/Neemle.ApiLite.Generator/", StringComparison.Ordinal))
            : [];
        foreach (var file in Generated(dir).Concat(runnerFiles))
            failures.Add($"CONSUMER_J_RUNTIMEONLY {mode} still emitted {Path.GetFileName(file)}");
        var gen = Path.Combine(dir, "gen");
        var added = Directory.Exists(gen)
            ? Directory.GetFiles(gen, "Peer.*.g.cs", SearchOption.AllDirectories).Length
            : 0;
        if (added == 0)
            failures.Add($"CONSUMER_J_RUNTIMEONLY {mode}: the peer generator added no tree, the build proves nothing");
    }
}
