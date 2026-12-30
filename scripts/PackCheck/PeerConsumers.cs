using System.Text.RegularExpressions;
using static PackCheck.ConsumerKit;

namespace PackCheck;

// The consumers of the peer contract: I (a peer generator adds a member, default mode), J (the same peer under
// pre-compile, runtime only and through another project), H (a materialized peer) and K (APILITE030 and #pragma).
internal static class PeerConsumers
{
    const string PeerRest = "PeerRestBody";
    const string PeerTool = "PeerToolShape";
    const string PeerNamespace = "PackConsumer.Peered";
    // CONSUMER I (APIL-46), the real compiler in default mode: a synthetic peer GENERATOR (tests/PackConsumer/Peer, a
    // net10.0 Roslyn component of no real library) adds one public property to a partial REST body and a partial
    // [McpTool] body shape in the SAME compiler run as the ApiLite generators. The analyzer of the package must report
    // APILITE031 once per type, at the type's SOURCE declaration (the compiler appends the peer's trees after the
    // source trees), the message must name the member, a promoted APILITE031 must fail the build with that diagnostic
    // alone, and #pragma / .editorconfig must each make the build clean.
    internal static void PeerAdded(ConsumerContext ctx)
    {
        var folder = Path.Combine(ctx.Root, "tests", "PackConsumer");
        var i = Consumer(ctx, "i");
        if (BuildPeer(ctx, folder, i) is not { } generator) return;
        var bodies = File.ReadAllText(Path.Combine(folder, "PeerBodies.cs"));
        DefaultMode(ctx, generator, bodies, i);
        WarningsAsErrors(ctx, generator, bodies);
        PragmaAndEditorconfig(ctx, generator, bodies);
        PeerAddedModes(ctx, generator, bodies, i, (dir, source) => Variant(generator, dir, source));
    }

    // The peer generator built in its own folder; its dll, or null after the failure is recorded.
    static string? BuildPeer(ConsumerContext ctx, string folder, string i)
    {
        var peer = Path.Combine(ctx.Work, "i-peer");
        Directory.CreateDirectory(peer);
        File.WriteAllText(
            Path.Combine(peer, "Peer.csproj"),
            File.ReadAllText(Path.Combine(folder, "Peer", "Peer.csproj.template")).Replace("__ROSLYN__", ctx.Roslyn));
        File.Copy(Path.Combine(folder, "Peer", "PeerGenerator.cs"), Path.Combine(peer, "PeerGenerator.cs"));
        File.Copy(Path.Combine(i, "nuget.config"), Path.Combine(peer, "nuget.config"));
        var built = Build(peer, ctx.Cache);
        var generator = Path.Combine(peer, "bin", "Release", "net10.0", "Peer.dll");
        if (built.Exit == 0 && File.Exists(generator)) return generator;
        ctx.Failures.Add($"CONSUMER_I_PEER the peer generator did not build (exit {built.Exit}):\n"
            + Tail(built.Output));
        return null;
    }

    // The consumer's sources, the peer generator as an analyzer of it, and optionally an .editorconfig.
    static string Variant(string generator, string dir, string source, string? editorconfig = null)
    {
        File.WriteAllText(Path.Combine(dir, "PeerBodies.cs"), source);
        File.WriteAllText(
            Path.Combine(dir, "Directory.Build.props"),
            $"<Project><ItemGroup><Analyzer Include=\"{generator}\" /></ItemGroup></Project>");
        if (editorconfig is not null) File.WriteAllText(Path.Combine(dir, ".editorconfig"), editorconfig);
        return dir;
    }

    // Default mode: one APILITE031 per type, at the source declaration, naming the member, and nothing else.
    static void DefaultMode(ConsumerContext ctx, string generator, string bodies, string i)
    {
        var failures = ctx.Failures;
        Variant(generator, i, bodies);
        var run = Build(i, ctx.Cache);
        Expect(failures, "I a peer generator adds a member, default mode", run, true);
        var found = Diagnostics(run.Output);
        PeerRan(failures, i, "default mode");
        foreach (var other in found.Where(d => d.Code != "APILITE031"))
            failures.Add($"CONSUMER_I_OTHER default mode reported {other.Code} besides APILITE031: {other.Text}");
        DefaultModeReports(failures, found, bodies);
    }

    static void DefaultModeReports(List<string> failures, List<Diag> found, string bodies)
    {
        var lines = bodies.Split('\n');
        foreach (var type in new[] { PeerRest, PeerTool })
        {
            var named = $"{PeerNamespace}.{type} has ";
            var mine = found
                .Where(d => d.Code == "APILITE031" && d.Text.StartsWith(named, StringComparison.Ordinal))
                .ToList();
            if (mine.Count != 1)
            {
                failures.Add($"CONSUMER_I_COUNT {type}: {mine.Count} APILITE031 report(s), expected exactly one");
                continue;
            }
            var line = Array.FindIndex(lines, l => Regex.IsMatch(l, $@"\bpartial (class|record) {type}\b")) + 1;
            if (mine[0].File != "PeerBodies.cs" || mine[0].Line != line)
                failures.Add($"CONSUMER_I_LOCATION {type}: reported at {mine[0].File}({mine[0].Line}), "
                    + $"expected PeerBodies.cs({line}), the source declaration");
            if (!Regex.IsMatch(mine[0].Text, @"\bPeerAdded\b"))
                failures.Add($"CONSUMER_I_MESSAGE {type}: the message does not name PeerAdded: {mine[0].Text}");
        }
        var total = found.Count(d => d.Code == "APILITE031");
        if (total != 2) failures.Add($"CONSUMER_I_COUNT {total} APILITE031 report(s) in all, expected two");
    }

    // APILITE031 promoted to an error: the build fails, with that diagnostic only.
    static void WarningsAsErrors(ConsumerContext ctx, string generator, string bodies)
    {
        var failures = ctx.Failures;
        var promoted = Build(Variant(generator, Consumer(ctx, "i-warnaserror"), bodies), ctx.Cache,
            "-p:WarningsAsErrors=APILITE031");
        var reported = Diagnostics(promoted.Output);
        if (promoted.Exit == 0) failures.Add("CONSUMER_I_WARNASERROR the build succeeded with APILITE031 an error");
        else if (reported.Count != 2 || reported.Any(d => d.Kind != "error" || d.Code != "APILITE031"))
            failures.Add("CONSUMER_I_WARNASERROR the failed build is not exactly the two APILITE031 errors:\n"
                + Tail(promoted.Output));
        else Console.WriteLine("  consumer I APILITE031 promoted to an error: failed on its two errors alone");
    }

    // A #pragma before each declaration and an .editorconfig severity of none each leave the build clean.
    static void PragmaAndEditorconfig(ConsumerContext ctx, string generator, string bodies)
    {
        var failures = ctx.Failures;
        var withPragma = bodies.Replace("[PeerExtends]", "#pragma warning disable APILITE031\n[PeerExtends]");
        var pragma = Variant(generator, Consumer(ctx, "i-pragma"), withPragma);
        Clean(failures, "CONSUMER_I_PRAGMA", "#pragma warning disable APILITE031", Build(pragma, ctx.Cache));
        PeerRan(failures, pragma, "pragma");
        var editorconfig = "root = true\n[*.cs]\ndotnet_diagnostic.APILITE031.severity = none\n";
        var config = Variant(generator, Consumer(ctx, "i-editorconfig"), bodies, editorconfig);
        Clean(failures, "CONSUMER_I_EDITORCONFIG", "an .editorconfig severity of none", Build(config, ctx.Cache));
        PeerRan(failures, config, "editorconfig");
    }

    // CONSUMER J (APIL-55), the same synthetic in-compiler peer generator under the other build modes.
    //   ApiLitePreCompile=true with ApiLitePreCompileReadPeers=false: the ApiLite generators stand down in the
    //   compiler and the runner wrote the files, but the peer still adds its member in the compiler run, so the
    //   analyzer (which stays) reports exactly one APILITE031 per type at the source declaration against the manifest
    //   the runner wrote (CONSUMER_J_COUNT); the runner's files equal the files of the default-mode build apart from
    //   location (CONSUMER_J_EQUAL).
    //   ApiLitePreCompile=true, reading peers (the default, APIL-40): the runner reads the member the peer adds, so no
    //   APILITE diagnostic is reported and its files are those of the in-compiler build of the source twin, the member
    //   written in source and no peer (CONSUMER_J_READ).
    //   What the runner itself prints is what it prints with no peer in the build, for one diagnostic it really prints
    //   (CONSUMER_J_RUNNER).
    //   ApiLiteRuntimeOnly=true, and a project that gets the package through another project, with the peer present:
    //   no APILITE031, no analyzer exception and no generated file (CONSUMER_J_RUNTIMEONLY).
    static void PeerAddedModes(
        ConsumerContext ctx, string generator, string bodies, string defaultMode, Func<string, string, string> variant)
    {
        var j = variant(Consumer(ctx, "j"), bodies);
        var run = Build(j, ctx.Cache, "-p:ApiLitePreCompile=true", "-p:ApiLitePreCompileReadPeers=false");
        Expect(ctx.Failures, "J a peer generator adds a member, ApiLitePreCompile=true", run, true);
        PreCompileReports(ctx.Failures, Diagnostics(run.Output), bodies);
        RunnerPrintsTheSame(ctx, bodies, variant);
        RunnerFilesEqualDefault(ctx.Failures, j, defaultMode);
        RunnerReadsThePeer(ctx, bodies, variant);
        RuntimeOnlyModes(ctx, generator, bodies, variant);
    }

    // What the peer adds, written in source: the twin of the reading row.
    const string PeerTwin = """
        namespace PackConsumer.Peered;

        public partial class PeerRestBody { public int PeerAdded { get; set; } }

        public sealed partial record PeerToolShape { public int PeerAdded { get; set; } }
        """;

    static void RunnerReadsThePeer(ConsumerContext ctx, string bodies, Func<string, string, string> variant)
    {
        var failures = ctx.Failures;
        var read = variant(Consumer(ctx, "j-read"), bodies);
        var run = Build(read, ctx.Cache, "-p:ApiLitePreCompile=true");
        Expect(failures, "J a peer generator adds a member, the runner reads it", run, true);
        var reported = Diagnostics(run.Output).Where(d => d.Code.StartsWith("APILITE", StringComparison.Ordinal));
        foreach (var found in reported)
            failures.Add($"CONSUMER_J_READ {found.Code} is reported for a member the runner read: {found.Text}");
        foreach (var inCompiler in Generated(read))
            failures.Add($"CONSUMER_J_READ the compiler wrote {Path.GetFileName(inCompiler)}");
        var twin = Consumer(ctx, "j-read-twin");
        File.WriteAllText(Path.Combine(twin, "PeerBodies.cs"), bodies);
        File.WriteAllText(Path.Combine(twin, "PeerTwin.cs"), PeerTwin);
        Expect(failures, "J the source twin of the peer's member", Build(twin, ctx.Cache), true);
        ReadFilesEqualTwin(failures, read, twin);
    }

    static void ReadFilesEqualTwin(List<string> failures, string read, string twin)
    {
        var expected = Generated(twin).ToDictionary(f => Path.GetFileName(f)!, f => File.ReadAllText(f));
        var actual = PeerReadKit.RunnerFiles(read).ToDictionary(f => Path.GetFileName(f.Key), f => f.Value);
        if (expected.Count == 0)
            failures.Add("CONSUMER_J_READ the source twin wrote no file, so there is nothing to compare");
        foreach (var name in expected.Keys.Union(actual.Keys).Order(StringComparer.Ordinal))
            if (expected.GetValueOrDefault(name) != actual.GetValueOrDefault(name))
                failures.Add($"CONSUMER_J_READ {name}: the runner's text differs from the source twin's");
    }

    static void PreCompileReports(List<string> failures, List<Diag> found, string bodies)
    {
        var lines = bodies.Split('\n');
        foreach (var type in new[] { PeerRest, PeerTool })
        {
            var named = $"{PeerNamespace}.{type} has ";
            var mine = found
                .Where(d => d.Code == "APILITE031" && d.Text.StartsWith(named, StringComparison.Ordinal)).ToList();
            var line = Array.FindIndex(lines, l => Regex.IsMatch(l, $@"\bpartial (class|record) {type}\b")) + 1;
            if (mine.Count != 1)
                failures.Add($"CONSUMER_J_COUNT {type}: {mine.Count} APILITE031 report(s) under "
                    + "ApiLitePreCompile=true, expected exactly one");
            else if (mine[0].File != "PeerBodies.cs" || mine[0].Line != line)
                failures.Add($"CONSUMER_J_COUNT {type}: reported at {mine[0].File}({mine[0].Line}), expected "
                    + $"PeerBodies.cs({line}), the source declaration");
        }
        var total = found.Count(d => d.Code == "APILITE031");
        if (total != 2)
            failures.Add($"CONSUMER_J_COUNT {total} APILITE031 report(s) in all under ApiLitePreCompile=true, "
                + "expected two");
        foreach (var other in found.Where(d => d.Code != "APILITE031" && d.File != "ApiLiteRunner"))
            failures.Add($"CONSUMER_J_COUNT ApiLitePreCompile=true reported {other.Code} besides APILITE031: "
                + other.Text);
    }

    // What the runner prints is what it prints with no peer in the build. The oracle is one diagnostic the runner
    // really prints (a json.lite build property it refuses, JSONLITE008, which fails the build in both runs): the
    // lists must be the same and not empty, so a runner that prints nothing cannot pass.
    static void RunnerPrintsTheSame(ConsumerContext ctx, string bodies, Func<string, string, string> variant)
    {
        const string refused = "-p:JsonLiteNaming=nonsense";
        var peered = Build(variant(Consumer(ctx, "j-runner"), bodies), ctx.Cache,
            "-p:ApiLitePreCompile=true", refused);
        var plain = Consumer(ctx, "j-runner-plain");
        File.WriteAllText(Path.Combine(plain, "PeerBodies.cs"), bodies);
        var unpeered = Build(plain, ctx.Cache, "-p:ApiLitePreCompile=true", refused);
        var withPeer = Printed(peered);
        var withoutPeer = Printed(unpeered);
        if (withoutPeer.Count == 0 || !withPeer.SequenceEqual(withoutPeer))
            ctx.Failures.Add("CONSUMER_J_RUNNER the runner prints [" + string.Join("; ", withPeer.Select(d => d.Code))
                + "] with the peer in the build and [" + string.Join("; ", withoutPeer.Select(d => d.Code))
                + "] without it (at least one expected)");
    }

    static List<Diag> Printed((int Exit, string Output) run) =>
        [.. Diagnostics(run.Output).Where(d => d.File == "ApiLiteRunner")];

    static void RunnerFilesEqualDefault(List<string> failures, string j, string defaultMode)
    {
        var runnerFiles = Directory.GetFiles(Path.Combine(j, "obj"), "*.g.cs", SearchOption.AllDirectories)
            .Where(f => f.Replace('\\', '/').Contains("/generated/Neemle.ApiLite.Generator/", StringComparison.Ordinal))
            .ToDictionary(f => Path.GetFileName(f)!, f => File.ReadAllBytes(f));
        var compilerFiles = Generated(defaultMode).ToDictionary(f => Path.GetFileName(f)!, f => File.ReadAllBytes(f));
        if (compilerFiles.Count == 0)
            failures.Add("CONSUMER_J_EQUAL the default-mode build wrote no file, so there is nothing to compare");
        foreach (var name in compilerFiles.Keys.Union(runnerFiles.Keys).Order(StringComparer.Ordinal))
        {
            if (!runnerFiles.TryGetValue(name, out var runnerText))
                failures.Add($"CONSUMER_J_EQUAL {name}: the default-mode build wrote it, the runner did not");
            else if (!compilerFiles.TryGetValue(name, out var compilerText))
                failures.Add($"CONSUMER_J_EQUAL {name}: the runner wrote it, the default-mode build did not");
            else if (!runnerText.AsSpan().SequenceEqual(compilerText))
                failures.Add($"CONSUMER_J_EQUAL {name}: the runner's text differs from the default-mode text");
        }
        foreach (var inCompiler in Generated(j))
            failures.Add($"CONSUMER_J_EQUAL the compiler wrote {Path.GetFileName(inCompiler)} under "
                + "ApiLitePreCompile=true");
    }

    static void RuntimeOnlyModes(
        ConsumerContext ctx, string generator, string bodies, Func<string, string, string> variant)
    {
        var failures = ctx.Failures;
        var runtimeOnly = variant(Consumer(ctx, "j-runtimeonly"), bodies);
        AnalyzerProbe(runtimeOnly, withoutComposer: false);
        RuntimeOnlyClean(
            failures, "ApiLiteRuntimeOnly=true", runtimeOnly,
            Build(runtimeOnly, ctx.Cache, "-p:ApiLiteRuntimeOnly=true"));
        var downstream = DownstreamOfA(ctx.Work, generator);
        AnalyzerProbe(downstream, withoutComposer: false);
        RuntimeOnlyClean(
            failures, "a package reached through another project", downstream, Build(downstream, ctx.Cache));
    }

    // Reached through another project: the downstream project holds a type the peer extends and gets the package
    // from consumer A, so the package's analyzer is not among its analyzers.
    static string DownstreamOfA(string work, string generator)
    {
        var downstream = Path.Combine(work, "j-transitive");
        Directory.CreateDirectory(downstream);
        File.WriteAllText(Path.Combine(downstream, "Downstream.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework>"
            + "<EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>"
            + "<CompilerGeneratedFilesOutputPath>$(MSBuildProjectDirectory)/gen</CompilerGeneratedFilesOutputPath>"
            + "<NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Remove=\"gen/**\" />"
            + "<ProjectReference Include=\"../a/Consumer.csproj\" /></ItemGroup></Project>");
        File.Copy(Path.Combine(work, "a", "nuget.config"), Path.Combine(downstream, "nuget.config"));
        File.WriteAllText(Path.Combine(downstream, "Downstream.cs"),
            "namespace PackConsumer.Peered { [System.AttributeUsage(System.AttributeTargets.Class)] "
            + "public sealed class PeerExtendsAttribute : System.Attribute { } }\n"
            + "namespace Down { [PackConsumer.Peered.PeerExtends] public partial class DownBody { } }\n");
        File.WriteAllText(Path.Combine(downstream, "Directory.Build.props"),
            $"<Project><ItemGroup><Analyzer Include=\"{generator}\" /></ItemGroup></Project>");
        return downstream;
    }

    // CONSUMER H (APIL-54), the peer contract for a MATERIALIZED peer: an MSBuild-only synthetic peer (a target of the
    // consumer that copies one source file into @(Compile)) completes a partial REST body with a [Required] property
    // and a partial [McpTool] body-shape class with the property and the longer constructor that binds it. The target
    // runs before the compiler (default mode) or before the ApiLitePreCompile target (pre-compile mode), so the
    // generators read the members as source. The build passes with warnings as errors and reports no APILITE031, and
    // the text the generators wrote carries the member in the validator, the OpenAPI schema and the JSON codec (in
    // pre-compile mode: the text the runner wrote). The text of the MCP tool is no longer read: Neemle.CSharpComposer
    // 0.7.1 lays it out differently and no pattern covers every layout. The runtime half is
    // MaterializedPeerRuntimeTests.
    internal static void Materialized(ConsumerContext ctx)
    {
        foreach (var preCompile in new[] { false, true }) MaterializedRow(ctx, preCompile);
    }

    static void MaterializedRow(ConsumerContext ctx, bool preCompile)
    {
        var failures = ctx.Failures;
        var name = preCompile ? "h-precompile" : "h";
        var dir = MaterializedConsumer(ctx, name, preCompile);

        // The failure line of one assertion: its own code in default mode, CONSUMER_H_PRECOMPILE in pre-compile
        // mode.
        string Code(string kind) => preCompile ? $"CONSUMER_H_PRECOMPILE ({kind})" : "CONSUMER_H_" + kind;
        var run = Build(dir, ctx.Cache, preCompile
            ? ["-p:TreatWarningsAsErrors=true", "-p:ApiLitePreCompile=true"]
            : ["-p:TreatWarningsAsErrors=true"]);
        if (run.Exit != 0)
        {
            failures.Add($"{Code("BUILD")} the consumer with a materialized peer did not build with warnings as "
                + $"errors (exit {run.Exit}):\n" + Tail(run.Output));
            return;
        }
        Console.WriteLine($"  consumer {name.ToUpperInvariant()} a materialized peer: build exit 0, "
            + "warnings as errors");
        foreach (var found in Diagnostics(run.Output).Where(x => x.Code == "APILITE031"))
            failures.Add($"{Code("FALSE_POSITIVE")} APILITE031 for a member the generators saw: {found.Text}");

        var written = preCompile
            ? Directory.GetFiles(Path.Combine(dir, "obj"), "*.g.cs", SearchOption.AllDirectories)
                .Where(f => f.Replace('\\', '/')
                    .Contains("/generated/Neemle.ApiLite.Generator/", StringComparison.Ordinal))
            : Generated(dir);
        string Text(string hint) => string.Concat(
            written.Where(f => Path.GetFileName(f) == hint).Select(File.ReadAllText));
        MaterializedFiles(failures, Code, Text);
    }

    static string MaterializedConsumer(ConsumerContext ctx, string name, bool preCompile)
    {
        var folder = Path.Combine(ctx.Root, "tests", "PackConsumer");
        var dir = Consumer(ctx, name);
        File.Copy(Path.Combine(folder, "MaterializedBodies.cs"), Path.Combine(dir, "MaterializedBodies.cs"));
        File.Copy(Path.Combine(folder, "MaterializedPeer.cs.txt"), Path.Combine(dir, "Peer.Materialized.cs.txt"));
        File.WriteAllText(
            Path.Combine(dir, "Directory.Build.targets"),
            "<Project><Target Name=\"MaterializePeer\" "
            + $"BeforeTargets=\"{(preCompile ? "ApiLitePreCompile" : "CoreCompile")}\">"
            + "<Copy SourceFiles=\"$(MSBuildProjectDirectory)/Peer.Materialized.cs.txt\" "
            + "DestinationFiles=\"$(MSBuildProjectDirectory)/obj/peer/Peer.Materialized.cs\" />"
            + "<ItemGroup><Compile Include=\"$(MSBuildProjectDirectory)/obj/peer/Peer.Materialized.cs\" />"
            + "</ItemGroup>"
            + "</Target></Project>");
        return dir;
    }

    // The text the generators wrote carries the member in the validator, the OpenAPI schema and the JSON codec.
    static void MaterializedFiles(List<string> failures, Func<string, string> code, Func<string, string> text)
    {
        var validators = text("ApiLite.Validators.g.cs");
        if (!validators.Contains("MaterializedRestBody", StringComparison.Ordinal)
            || !validators.Contains("Added is required", StringComparison.Ordinal))
            failures.Add($"{code("VALIDATOR")} the validator text has no rule for MaterializedRestBody.Added");
        var schemas = Regex.Match(text("ApiLite.OpenApi.g.cs"), @"Schemas = ""(?<s>(?:\\.|[^""\\])*)"";");
        if (!SchemaRequiresOnly(schemas.Groups["s"].Value, "MaterializedRestBody", "added"))
            failures.Add($"{code("SCHEMA")} the Schemas of ApiLite.OpenApi.g.cs do not give MaterializedRestBody "
                + "a property added and the required list [added], exactly");
        if (CodecWireKeyFault(text("ApiLite.JsonCodecs.g.cs")) is { } fault)
            failures.Add($"{code("CODEC")} ApiLite.JsonCodecs.g.cs {fault}");
    }

    // The wire key of the member, as the codec states it: the JSON name "added" (the member's name in the
    // consumer's naming) is written with WritePropertyName and is in the table of names the reader matches, and no
    // codec string spells it any other way. Null when the codec does.
    static string? CodecWireKeyFault(string codecs)
    {
        if (!codecs.Contains("MaterializedRestBody", StringComparison.Ordinal))
            return "has no codec for MaterializedRestBody";
        if (!Regex.IsMatch(codecs, @"WritePropertyName\(\s*""added""\s*\)"))
            return "does not write MaterializedRestBody.Added under the wire key \"added\"";
        if (!Regex.IsMatch(codecs, @"JsonLiteNames\([^;]*""added"""))
            return "does not read MaterializedRestBody.Added under the wire key \"added\" "
                + "(it is not in the name table)";
        return codecs.Contains("\"Added\"", StringComparison.Ordinal)
            ? "spells the wire key of MaterializedRestBody.Added as \"Added\" as well"
            : null;
    }

    // CONSUMER K (APIL-50), APILITE030 and #pragma warning disable in both build modes. Two actions take a generic body
    // with a [Required] rule (no validator is generated for it, so each body parameter gets APILITE030); the second is
    // written between #pragma warning disable APILITE030 and restore, the first is its unsuppressed twin. Counted as
    // lines of the build output, distinct by text, per action:
    //   default mode: the compiler's pragma applies: Plain 1, Quiet 0 (CONSUMER_K_DEFAULT);
    //   ApiLitePreCompile=true: the runner prints what the generator driver reports and applies no #pragma, so it
    //   prints Plain 1, Quiet 1 (CONSUMER_K_PRECOMPILE). Since APIL-70 the runner prints a located diagnostic in the
    //   canonical form "path(line,column): warning ID: message", which the Exec task that starts it reads as a build
    //   warning whatever the importance of the runner's standard output (low): both lines are build warnings at the
    //   default verbosity, and the build counts them (CONSUMER_K_PRECOMPILE_SURFACE). The Runner option filtering
    //   (APIL-58) is about the build properties the generators are given; it does not touch what the runner prints
    //   (Program.cs, run.Diagnostics).
    const string UncheckedBodies = """
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace PackConsumer.Unchecked;

        public sealed record Payload<T>([property: Required] string Name, T Id);

        [ApiController("unchecked")]
        public sealed class UncheckedRows
        {
            [Post("plain")]
            public Task<Outcome<int>> Plain(Payload<Guid> body) => throw new NotImplementedException();

        #pragma warning disable APILITE030
            [Post("quiet")]
            public Task<Outcome<int>> Quiet(Payload<Guid> body) => throw new NotImplementedException();
        #pragma warning restore APILITE030
        }
        """;

    internal static void UncheckedPragma(ConsumerContext ctx)
    {
        var failures = ctx.Failures;
        foreach (var preCompile in new[] { false, true })
        {
            var name = preCompile ? "k-precompile" : "k";
            var dir = Consumer(ctx, name);
            File.WriteAllText(Path.Combine(dir, "UncheckedBodies.cs"), UncheckedBodies);
            // Minimal verbosity, below the runner's own standard output (low importance): a line shown here is a build
            // warning, and the closing summary counts them. Since APIL-70 the runner's located lines are.
            var run = Build(dir, ctx.Cache, preCompile ? ["-v", "m", "-p:ApiLitePreCompile=true"] : ["-v", "m"]);
            var mode = preCompile ? "ApiLitePreCompile=true" : "default mode";
            if (run.Exit != 0)
            {
                failures.Add($"CONSUMER_K_BUILD {mode}: the consumer with two unchecked bodies did not build "
                    + $"(exit {run.Exit}):\n" + Tail(run.Output));
                continue;
            }
            UncheckedLines(failures, run.Output, preCompile, mode);
            if (preCompile) UncheckedSurface(failures, run.Output);
        }
    }

    static void UncheckedLines(List<string> failures, string output, bool preCompile, string mode)
    {
        var lines = new HashSet<string>(StringComparer.Ordinal);
        foreach (var text in output.Split('\n'))
        {
            var m = Regex.Match(text.TrimEnd('\r'), @"warning APILITE030: (?<text>.*?)(?: \[[^\]]*\])?$");
            if (m.Success) lines.Add(m.Groups["text"].Value);
        }
        int Count(string action) => lines.Count(l => l.Contains($"of action '{action}'", StringComparison.Ordinal));
        var expected = (Plain: 1, Quiet: preCompile ? 1 : 0);
        var code = preCompile ? "CONSUMER_K_PRECOMPILE" : "CONSUMER_K_DEFAULT";
        if (lines.Count != Count("Plain") + Count("Quiet") || (Count("Plain"), Count("Quiet")) != expected)
            failures.Add($"{code} {mode}: APILITE030 printed {Count("Plain")} line(s) for Plain and "
                + $"{Count("Quiet")} for Quiet under #pragma warning disable (of {lines.Count} in all), "
                + $"expected {expected.Plain} and {expected.Quiet}:\n" + Tail(output));
        else Console.WriteLine($"  consumer K {mode}: APILITE030 Plain {expected.Plain}, Quiet {expected.Quiet}");
    }

    // What the build itself reports: the runner's located lines are MSBuild warnings, one for each action (Plain and
    // Quiet: the runner applies no #pragma).
    static void UncheckedSurface(List<string> failures, string output)
    {
        var summary = Regex.Match(output, @"^\s*(\d+) Warning\(s\)\s*$", RegexOptions.Multiline);
        if (!summary.Success || summary.Groups[1].Value != "2")
            failures.Add("CONSUMER_K_PRECOMPILE_SURFACE ApiLitePreCompile=true: the build reports "
                + (summary.Success ? summary.Groups[1].Value : "no count of") + " warning(s), expected 2 "
                + "(the runner's APILITE030 lines are canonical, so MSBuild reads them as warnings)");
    }
}
