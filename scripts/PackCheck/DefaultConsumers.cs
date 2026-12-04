using System.Text.RegularExpressions;
using static PackCheck.ConsumerKit;

namespace PackCheck;

// The consumers that build the package as a plain reference: A (the default), B (runtime only), C (analyzers only),
// F (an executable), E (downstream of A) and G (a second library adds the Composer analyzer path).
internal static class DefaultConsumers
{
    // Consumer A: the default reference.
    internal static string A(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        var a = Consumer(ctx, "a");
        Expect(failures, "A default reference", Build(a, cache), true);
        foreach (var hint in new[] { "ApiLite.Validators.g.cs", "ApiLite.OpenApi.g.cs", "ApiLite.JsonCodecs.g.cs" })
            if (!Generated(a).Any(f => Path.GetFileName(f) == hint)) failures.Add($"CONSUMER_A the default reference emitted no {hint} (generator, Composer or the json.lite emitter unreachable)");
        if (Directory.Exists(Path.Combine(a, "gen")) && Directory.GetFiles(Path.Combine(a, "gen"), "*.g.cs", SearchOption.AllDirectories)
                .Any(f => f.Replace('\\', '/').Contains("/Neemle.JsonLite.Generator/", StringComparison.Ordinal)))
            failures.Add("CONSUMER_A the standalone json.lite generator emitted codecs beside the embedded emitter: an assembly must be served by one emitter");
        foreach (var dll in Directory.Exists(Path.Combine(a, "bin")) ? Directory.GetFiles(Path.Combine(a, "bin"), "*.dll", SearchOption.AllDirectories) : [])
            if (Path.GetFileName(dll).StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal))
                failures.Add($"CONSUMER_A a compiler assembly reached the consumer's output: {Path.GetFileName(dll)}");
        return a;
    }

    // Consumer B: ApiLiteRuntimeOnly=true.
    internal static void B(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        var b = Consumer(ctx, "b");
        AnalyzerProbe(b, withoutComposer: false);
        var bRun = Build(b, cache, "-p:ApiLiteRuntimeOnly=true");
        Expect(failures, "B ApiLiteRuntimeOnly=true", bRun, true);
        if (Generated(b).Any()) failures.Add("CONSUMER_B ApiLiteRuntimeOnly=true still emitted generated files");
        if (ScopedAnalyzers(b) is not { } bScoped || bScoped.Contains("Neemle.ApiLite.Generator"))
            failures.Add("CONSUMER_B_ANALYZER ApiLiteRuntimeOnly=true left the package's analyzer assembly in the "
                + "compiler's list, or the list was not probed");
        foreach (var found in Diagnostics(bRun.Output).Where(x => x.Code is "APILITE031" or "AD0001"))
            failures.Add("CONSUMER_B_ANALYZER ApiLiteRuntimeOnly=true loaded the analyzer anyway: "
                + $"{found.Code} {found.Text}");
    }

    // Consumer C: an analyzer-only reference.
    internal static void C(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        var c = Consumer(ctx, "c", "IncludeAssets=\"analyzers\"");
        var cRun = Build(c, cache);
        if (cRun.Exit == 0) failures.Add("CONSUMER_C an analyzer-only reference compiled although the runtime types are missing");
        else if (!Regex.IsMatch(cRun.Output, "error CS0(234|246|103)")) failures.Add("CONSUMER_C the analyzer-only consumer failed, but not on a missing runtime type:\n" + Tail(cRun.Output));
        else Console.WriteLine($"  consumer C IncludeAssets=analyzers: build exit {cRun.Exit} on a missing runtime type, as required");
    }

    // Consumer F: an executable consumer.
    internal static void F(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        var f = Consumer(ctx, "f");
        File.WriteAllText(Path.Combine(f, "Main.cs"), "public static class EntryPoint { public static int Main() { _ = PackConsumer.Probe.Ok(); return 0; } }\n");
        Expect(failures, "F an executable consumer", Build(f, cache, "-p:OutputType=Exe"), true);
        var fOutput = Directory.Exists(Path.Combine(f, "bin"))
            ? Directory.GetFiles(Path.Combine(f, "bin"), "*.dll", SearchOption.AllDirectories).Select(p => Path.GetFileName(p)!).Distinct().Order(StringComparer.Ordinal).ToList()
            : [];
        Console.WriteLine("  consumer F output assemblies: " + string.Join(", ", fOutput));
        if (!fOutput.Contains("Neemle.ApiLite.Runtime.dll")) failures.Add("CONSUMER_F the executable's output lacks the runtime assembly");
        if (!fOutput.Contains("Neemle.JsonLite.Runtime.dll")) failures.Add("CONSUMER_F the executable's output lacks the json.lite runtime the generated codecs call");
        foreach (var foreign in fOutput.Where(n => n.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal) || n.StartsWith("Neemle.CSharpComposer", StringComparison.Ordinal)
                     || n is "Neemle.JsonLite.Emit.dll" or "Neemle.JsonLite.Generator.dll"))
            failures.Add($"CONSUMER_F a build-time dependency reached the executable's output: {foreign}");
    }

    // Consumer E: a project downstream of consumer A.
    internal static string E(ConsumerContext ctx, string a)
    {
        var work = ctx.Work;
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        var e = Path.Combine(work, "e");
        Directory.CreateDirectory(e);
        File.WriteAllText(Path.Combine(e, "Downstream.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>"
            + "<CompilerGeneratedFilesOutputPath>$(MSBuildProjectDirectory)/gen</CompilerGeneratedFilesOutputPath><NuGetAudit>false</NuGetAudit></PropertyGroup>"
            + "<ItemGroup><Compile Remove=\"gen/**\" /><ProjectReference Include=\"../a/Consumer.csproj\" /></ItemGroup></Project>");
        File.Copy(Path.Combine(a, "nuget.config"), Path.Combine(e, "nuget.config"));
        File.WriteAllText(Path.Combine(e, "Downstream.cs"), "public static class Downstream { public static Neemle.ApiLite.Outcome<int> Value() => PackConsumer.Probe.Ok(); }\n");
        Expect(failures, "E downstream of a consumer", Build(e, cache), true);
        if (Generated(e).Any()) failures.Add("CONSUMER_E a project that only references a consumer of the package loaded the generator");
        return e;
    }

    // Consumer G: a second library adds the same Composer analyzer path.
    internal static void G(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        var g = Consumer(ctx, "g");
        File.WriteAllText(Path.Combine(g, "Directory.Build.targets"),
            "<Project><Target Name=\"OtherLibraryComposerAnalyzer\" BeforeTargets=\"CoreCompile\" DependsOnTargets=\"ResolveReferences\"><ItemGroup>"
            + "<Analyzer Include=\"@(ReferencePath)\" Condition=\"'%(ReferencePath.NuGetPackageId)' == 'Neemle.CSharpComposer' And '%(ReferencePath.Filename)' == 'Neemle.CSharpComposer'\" />"
            + "</ItemGroup></Target></Project>");
        Expect(failures, "G a second library adds the same Composer analyzer path", Build(g, cache), true);
        if (!Generated(g).Any(f => Path.GetFileName(f) == "ApiLite.Validators.g.cs")) failures.Add("CONSUMER_G with the Composer path added twice the generator emitted nothing");
    }
}
