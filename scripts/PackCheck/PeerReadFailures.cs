using static PackCheck.ConsumerKit;
using static PackCheck.PeerReadKit;

namespace PackCheck;

// CONSUMER PR (APIL-40): a peer that cannot load and one that throws are one warning each and the build succeeds
// (CONSUMER_PR_FAILING); ApiLitePreCompile with ApiLiteJson=stj and PublishAot builds (CONSUMER_PR_STJ_AOT, CS9144);
// with reading off the runner is given today's compiler and no peer (CONSUMER_PR_OFF).
internal static class PeerReadFailures
{
    const string Throwing = "context.RegisterSourceOutput(context.CompilationProvider, static (_, _) => "
        + "throw new InvalidOperationException(\"planted\"));";

    internal static void Failing(ConsumerContext ctx)
    {
        var constant = PeerReadSources.Constant(4);
        var good = Peer(ctx, "Good", PeerReadSources.Emitting(constant), ctx.Roslyn);
        var thrower = Peer(ctx, "Thrower", PeerReadSources.Generator(Throwing), ctx.Roslyn);
        if (good is null || thrower is null) return;
        var broken = Path.Combine(ctx.Work, "Broken.dll");
        File.WriteAllText(broken, "not an assembly");
        var properties = "<ApiLitePreCompile>true</ApiLitePreCompile>"
            + "<ApiLiteAllowGeneratorFailure>true</ApiLiteAllowGeneratorFailure>";
        var read = Project(ctx, "pr-failing", properties, Analyzer(broken, thrower, good),
            ("Host.cs", PeerReadSources.LimitHost));
        var twin = Project(ctx, "pr-failing-twin", properties, "",
            ("Host.cs", PeerReadSources.LimitHost), ("Supplied.cs", constant));
        var run = Build(read, ctx.Cache);
        Expect(ctx.Failures, "PR a peer that cannot load and one that throws", run, true);
        Expect(ctx.Failures, "PR the twin of the failing peers", Build(twin, ctx.Cache), true);
        SameFiles(ctx.Failures, "CONSUMER_PR_FAILING", twin, read);
        if (Count(run, "PRECOMPILE010") != 1 || Count(run, "PRECOMPILE011") != 1)
            ctx.Failures.Add($"CONSUMER_PR_FAILING {Count(run, "PRECOMPILE010")} PRECOMPILE010 and "
                + $"{Count(run, "PRECOMPILE011")} PRECOMPILE011, expected one each:\n" + Tail(run.Output));
    }

    internal static void StjAot(ConsumerContext ctx)
    {
        const string properties = "<ApiLiteJson>stj</ApiLiteJson><PublishAot>true</PublishAot>";
        var compiler = Framed(ctx, "pr-aot", properties);
        var runner = Framed(ctx, "pr-aot-precompile", properties);
        var inCompiler = Build(compiler, ctx.Cache);
        Expect(ctx.Failures, "PR stj and PublishAot in the compiler", inCompiler, true);
        var preCompiled = Build(runner, ctx.Cache, PreCompile);
        Expect(ctx.Failures, "PR stj and PublishAot with ApiLitePreCompile=true", preCompiled, true);
        var endpoints = Generated(compiler).Where(f => Path.GetFileName(f) == "ApiLite.Endpoints.g.cs").ToList();
        if (endpoints.Count != 1
            || File.ReadAllText(endpoints[0]).Contains("RequestDelegate", StringComparison.Ordinal))
            ctx.Failures.Add("CONSUMER_PR_STJ_AOT the in-compiler endpoints are missing or name RequestDelegate");
    }

    static string Framed(ConsumerContext ctx, string name, string properties)
    {
        var dir = Consumer(ctx, name);
        File.Delete(Path.Combine(dir, "Probe.cs"));
        File.WriteAllText(Path.Combine(dir, "Consumer.csproj"), PeerReadSources.FrameworkProject
            .Replace("__PROPERTIES__", properties + "<EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>"
                + "<CompilerGeneratedFilesOutputPath>$(MSBuildProjectDirectory)/gen</CompilerGeneratedFilesOutputPath>")
            .Replace("__VERSION__", ctx.Version));
        File.WriteAllText(Path.Combine(dir, "Host.cs"), PeerReadSources.Framework);
        return dir;
    }

    internal static void Off(ConsumerContext ctx)
    {
        const string added = "namespace PackConsumer.Limited { public sealed partial class Body "
            + "{ public int Added { get; set; } } }";
        const string body = "using Neemle.ApiLite;\nnamespace PackConsumer.Limited;\n"
            + "public sealed partial class Body { public string? Name { get; set; } }\n"
            + "[ApiController(\"off\")] public sealed class Rows { [Post(\"add\")] public Task<Outcome<int>> "
            + "Add(Body body) => throw new NotImplementedException(); }\n";
        if (Peer(ctx, "Adding", PeerReadSources.Emitting(added), ctx.Roslyn) is not { } peer) return;
        var on = "<ApiLitePreCompile>true</ApiLitePreCompile>";
        var off = Project(ctx, "pr-off", on, Analyzer(peer), ("Host.cs", body));
        var plain = Project(ctx, "pr-off-plain", on, "", ("Host.cs", body));
        var run = Build(off, ctx.Cache, ReadOff);
        Expect(ctx.Failures, "PR a peer adds a member, reading off", run, true);
        Expect(ctx.Failures, "PR the same host without the peer", Build(plain, ctx.Cache), true);
        SameFiles(ctx.Failures, "CONSUMER_PR_OFF", plain, off);
        if (Count(run, "APILITE031") != 1)
            ctx.Failures.Add($"CONSUMER_PR_OFF {Count(run, "APILITE031")} APILITE031 with reading off, expected one");
        SdkCompiler(ctx, off, peer, body);
    }

    // With reading off the options file names no directory of the SDK's compiler; with reading on it names it first.
    static void SdkCompiler(ConsumerContext ctx, string off, string peer, string body)
    {
        var on = Project(ctx, "pr-off-on", "<ApiLitePreCompile>true</ApiLitePreCompile>", Analyzer(peer),
            ("Host.cs", body));
        Expect(ctx.Failures, "PR the same host, reading on", Build(on, ctx.Cache), true);
        if (Probes(off).Any(p => p.EndsWith("bincore", StringComparison.Ordinal)))
            ctx.Failures.Add("CONSUMER_PR_OFF the SDK's compiler is probed with reading off");
        if (Probes(on).FirstOrDefault()?.EndsWith("bincore", StringComparison.Ordinal) != true)
            ctx.Failures.Add("CONSUMER_PR_OFF the SDK's compiler is not the first probe with reading on: "
                + string.Join(", ", Probes(on)));
    }

    static List<string> Probes(string dir)
    {
        var files = Directory.Exists(Path.Combine(dir, "obj"))
            ? Directory.GetFiles(Path.Combine(dir, "obj"), "options.txt", SearchOption.AllDirectories)
            : [];
        return files.Length != 1
            ? []
            : File.ReadAllLines(files[0]).Where(l => l.StartsWith("ApiLiteRunnerProbe=", StringComparison.Ordinal))
                .Select(l => l["ApiLiteRunnerProbe=".Length..]).ToList();
    }
}
