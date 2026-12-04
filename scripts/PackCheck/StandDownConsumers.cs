using System.Text.RegularExpressions;
using static PackCheck.ConsumerKit;
using static PackCheck.ProcessRunner;

namespace PackCheck;

// The pre-compile (stand-down) consumers: D and its analyzer arms, the aliases, the late selection, the strict build
// without the Composer, runtime-only combined with pre-compile, and the packed runner probes.
internal static class StandDownConsumers
{
    // Consumer D: ApiLitePreCompile=true.
    internal static void D(ConsumerContext ctx, string a)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        var d = Consumer(ctx, "d");
        AnalyzerProbe(d, withoutComposer: false);
        var dRun = Build(d, cache, "-p:ApiLitePreCompile=true");
        Expect(failures, "D ApiLitePreCompile=true", dRun, true);
        var dFiles = Directory.GetFiles(Path.Combine(d, "obj"), "*.g.cs", SearchOption.AllDirectories)
            .Where(f => f.Replace('\\', '/').Contains("/generated/Neemle.ApiLite.Generator/", StringComparison.Ordinal)).ToList();
        DAnalyzerAndSilence(failures, d, dFiles);
        DEqualsCompiler(failures, a, dFiles);
    }

    // APIL-53: under ApiLitePreCompile the package's analyzer assembly stays in the compiler's analyzer list, and the
    // generators in it stand down: the compiler writes no file, the runner's are the only ones.
    static void DAnalyzerAndSilence(List<string> failures, string d, List<string> dFiles)
    {
        if (!ProbedAnalyzers(d).Contains("Neemle.ApiLite.Generator"))
            failures.Add("CONSUMER_D_ANALYZER_ABSENT the compiler's analyzer list under "
                + "ApiLitePreCompile=true lacks Neemle.ApiLite.Generator: "
                + string.Join(", ", ProbedAnalyzers(d)));
        if (dFiles.Count == 0)
            failures.Add("CONSUMER_D_STANDDOWN the runner wrote no file, so the compiler standing down "
                + "proves nothing");
        foreach (var inCompiler in Generated(d))
            failures.Add("CONSUMER_D_STANDDOWN a generator still ran in the compiler under "
                + $"ApiLitePreCompile=true: {Path.GetFileName(inCompiler)}");
    }

    // The runner's output equals the in-compiler output of consumer A, file by file.
    static void DEqualsCompiler(List<string> failures, string a, List<string> dFiles)
    {
        var aValidators = Generated(a).FirstOrDefault(f => Path.GetFileName(f) == "ApiLite.Validators.g.cs");
        var dValidators = dFiles.FirstOrDefault(f => Path.GetFileName(f) == "ApiLite.Validators.g.cs");
        if (dValidators is null) failures.Add("CONSUMER_D the packaged runner wrote no ApiLite.Validators.g.cs");
        else if (aValidators is null || !File.ReadAllBytes(aValidators).AsSpan().SequenceEqual(File.ReadAllBytes(dValidators)))
            failures.Add("CONSUMER_D the runner's output differs from the in-compiler output for ApiLite.Validators.g.cs");
        var aCodecs = Generated(a).FirstOrDefault(f => Path.GetFileName(f) == "ApiLite.JsonCodecs.g.cs");
        var dCodecs = dFiles.FirstOrDefault(f => Path.GetFileName(f) == "ApiLite.JsonCodecs.g.cs");
        if (dCodecs is null) failures.Add("CONSUMER_D the packaged runner wrote no ApiLite.JsonCodecs.g.cs (the json.lite emitter was not found among its probes)");
        else if (aCodecs is null || !File.ReadAllBytes(aCodecs).AsSpan().SequenceEqual(File.ReadAllBytes(dCodecs)))
            failures.Add("CONSUMER_D the runner's output differs from the in-compiler output for ApiLite.JsonCodecs.g.cs");
        var aSeen = Generated(a).FirstOrDefault(f => Path.GetFileName(f) == "ApiLite.SeenMembers.g.cs");
        var dSeen = dFiles.FirstOrDefault(f => Path.GetFileName(f) == "ApiLite.SeenMembers.g.cs");
        if (aSeen is null)
            failures.Add("CONSUMER_D_SEENMEMBERS the default reference (consumer A) emitted no "
                + "ApiLite.SeenMembers.g.cs, so there is nothing to compare");
        else if (dSeen is null)
            failures.Add("CONSUMER_D_SEENMEMBERS the packaged runner wrote no ApiLite.SeenMembers.g.cs "
                + "(the generator is missing from the runner's set)");
        else if (!File.ReadAllBytes(aSeen).AsSpan().SequenceEqual(File.ReadAllBytes(dSeen)))
            failures.Add("CONSUMER_D_SEENMEMBERS the runner's output differs from the in-compiler output "
                + "for ApiLite.SeenMembers.g.cs");
    }

    internal static void DNoComposer(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        // The analyzer reads a manifest and a shared predicate and nothing that writes C#: it must load and
        // run in a compiler that is not given the Composer analyzer path the package adds.
        var dBare = Consumer(ctx, "d-nocomposer");
        AnalyzerProbe(dBare, withoutComposer: true);
        var bareRun = Build(dBare, cache, "-p:ApiLitePreCompile=true");
        var bareAnalyzers = ProbedAnalyzers(dBare);
        var broken = Diagnostics(bareRun.Output).Where(x => x.Code is "AD0001" or "CS8032" or "CS8034").ToList();
        if (bareRun.Exit != 0 || broken.Count != 0 || !bareAnalyzers.Contains("Neemle.ApiLite.Generator")
            || bareAnalyzers.Contains("Neemle.CSharpComposer"))
            failures.Add("CONSUMER_D_ANALYZER_NEEDS_COMPOSER without the Composer analyzer path the analyzer "
                + $"did not load cleanly (exit {bareRun.Exit}, analyzers [{string.Join(", ", bareAnalyzers)}], "
                + $"{broken.Count} analyzer failure(s)):\n" + Tail(bareRun.Output));
        else Console.WriteLine("  consumer D without the Composer analyzer path: the analyzer loaded and ran "
            + "cleanly");
    }

    // APIL-44 FULL round 1 reviewer arm, admitted unchanged.
    internal static void Alias(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        foreach (var value in new[] { "yes", "on" })
        {
            var alias = Consumer(ctx, "d-alias-" + value);

            var run = Build(alias, cache, "-p:ApiLitePreCompile=" + value);
            Expect(failures, "D stand-down value " + value, run, true);

            var obj = Path.Combine(alias, "obj");
            var runnerFiles = Directory.Exists(obj)
                ? Directory.GetFiles(obj, "*.g.cs", SearchOption.AllDirectories)
                    .Where(p => p.Replace('\\', '/')
                        .Contains("/generated/Neemle.ApiLite.Generator/",
                            StringComparison.Ordinal))
                    .ToArray()
                : [];

            if (runnerFiles.Length > 0 && Generated(alias).Any())
                failures.Add(
                    "CONSUMER_D_ALIAS duplicate runner/compiler output for " + value);
        }
    }

    // APIL-44 FULL round 2 reviewer arm (F6), admitted unchanged.
    internal static void Late(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        var late = Consumer(ctx, "d-late");
        File.WriteAllText(Path.Combine(late, "Directory.Build.targets"), """
            <Project>
              <Target Name="EnableApiLiteLate" BeforeTargets="PrepareForBuild">
                <PropertyGroup>
                  <ApiLitePreCompile>true</ApiLitePreCompile>
                </PropertyGroup>
              </Target>
            </Project>
            """);
        var run = Build(late, cache);
        Expect(failures, "D late precompile selection", run, true);
        var obj = Path.Combine(late, "obj");
        var runnerFiles = Directory.Exists(obj)
            ? Directory.GetFiles(obj, "*.g.cs", SearchOption.AllDirectories)
                .Where(p => p.Replace('\\', '/').Contains(
                    "/generated/Neemle.ApiLite.Generator/", StringComparison.Ordinal))
                .ToArray()
            : [];
        if (runnerFiles.Length == 0)
            failures.Add("CONSUMER_D_LATE runner output absent");
        if (Generated(late).Any())
            failures.Add("CONSUMER_D_LATE compiler failed to stand down");
    }

    // APIL-53 FULL round 1 reviewer arm, admitted unchanged.
    internal static void StrictBare(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        var strictBare = Consumer(ctx, "d-nocomposer-strict");
        AnalyzerProbe(strictBare, withoutComposer: true);

        var strictRun = Build(
            strictBare, cache, "-p:ApiLitePreCompile=true", "-warnaserror");

        Clean(
            failures,
            "CONSUMER_D_ANALYZER_NEEDS_COMPOSER",
            "pre-compile without Composer, with warnings promoted",
            strictRun);
    }

    // APIL-53 FULL round 2 reviewer arm (F3), admitted unchanged.
    internal static void RuntimeOnlyWithPreCompile(ConsumerContext ctx, string e)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        var combined = Consumer(ctx, "b-precompile-runtimeonly");
        AnalyzerProbe(combined, withoutComposer: false);

        var combinedRun = Build(
            combined, cache,
            "-p:ApiLiteRuntimeOnly=true",
            "-p:ApiLitePreCompile=true");

        Clean(
            failures,
            "CONSUMER_PRECOMPILE_RUNTIMEONLY",
            "runtime-only combined with pre-compile",
            combinedRun);

        // E already references A and has no direct package reference.
        // The global property also reaches A, where pre-compile is eligible.
        AnalyzerProbe(e, withoutComposer: false);
        var transitiveRun = Build(
            e, cache, "-p:ApiLitePreCompile=true");

        Clean(
            failures,
            "CONSUMER_PRECOMPILE_TRANSITIVE",
            "transitive consumer with global pre-compile",
            transitiveRun);
    }

    // The packed runner against the declared compiler, against the SDK compiler, and with no compiler at all.
    internal static void RunnerProbes(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var composer = ctx.Composer;
        var roslyn = ctx.Roslyn;
        var jsonLite = ctx.JsonLite;
        var packageDir = Path.Combine(cache, "neemle.apilite", ctx.Version.ToLowerInvariant());
        var runner = Path.Combine(packageDir, "tools", "runner", "Neemle.ApiLite.Runner.dll");
        var declared = new[]
        {
            LibDirectory(Path.Combine(cache, "microsoft.codeanalysis.csharp", roslyn)),
            LibDirectory(Path.Combine(cache, "microsoft.codeanalysis.common", roslyn)),
            LibDirectory(Path.Combine(cache, "neemle.csharpcomposer", composer)),
            Path.Combine(cache, "neemle.jsonlite", jsonLite.ToLowerInvariant(), "analyzers", "dotnet", "cs"),
            Path.Combine(packageDir, "analyzers", "dotnet", "cs"),
        };
        foreach (var dir in declared.Where(dir => !Directory.Exists(dir))) ctx.Failures.Add($"RUNNER_PROBE the restored directory {dir} does not exist");
        RunnerAgainstDeclared(ctx, runner, declared);
        RunnerAgainstSdk(ctx, runner, declared);
        RunnerWithoutCompiler(ctx, runner);
    }

    static void RunnerAgainstDeclared(ConsumerContext ctx, string runner, string[] declared)
    {
        var selfTest = Dotnet(ctx.Work, [runner, "--self-test"], ("APILITE_RUNNER_PROBE", string.Join(Path.PathSeparator, declared)));
        if (selfTest.Exit != 0 || !selfTest.Output.Contains("self-test PASS", StringComparison.Ordinal))
            ctx.Failures.Add("RUNNER_DECLARED the packed runner's self-test against the declared compiler failed:\n" + Tail(selfTest.Output));
    }

    static void RunnerAgainstSdk(ConsumerContext ctx, string runner, string[] declared)
    {
        var failures = ctx.Failures;
        var sdkCompiler = SdkCompilerDirectory(ctx.Work);
        if (sdkCompiler is null) failures.Add("RUNNER_SDK the SDK's own compiler directory was not found");
        else
        {
            var sdk = Dotnet(ctx.Work, [runner, "--self-test"], ("APILITE_RUNNER_PROBE", string.Join(Path.PathSeparator, new[] { sdkCompiler }.Concat(declared.Skip(2)))));
            if (sdk.Exit != 0 || !sdk.Output.Contains("self-test PASS", StringComparison.Ordinal))
                failures.Add($"RUNNER_SDK the packed runner's self-test against the SDK compiler ({sdkCompiler}) failed:\n" + Tail(sdk.Output));
            else Console.WriteLine($"  runner self-test passed against the SDK compiler in {sdkCompiler}");
        }
    }

    static void RunnerWithoutCompiler(ConsumerContext ctx, string runner)
    {
        var work = ctx.Work;
        var none = Dotnet(work, [runner, Path.Combine(work, "none-out"), Path.Combine(work, "none-sources.txt"), Path.Combine(work, "none-refs.txt")], ("APILITE_RUNNER_PROBE", ""));
        if (none.Exit != 1 || !none.Output.Contains("PRECOMPILE006", StringComparison.Ordinal) || none.Output.Contains("Unhandled exception", StringComparison.Ordinal))
            ctx.Failures.Add("RUNNER_NEGATIVE without the compiler the runner must stop with error PRECOMPILE006 and exit 1, not abort:\n" + Tail(none.Output));
    }
}
