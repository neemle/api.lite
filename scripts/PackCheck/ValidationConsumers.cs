using static PackCheck.ConsumerKit;

namespace PackCheck;

// CONSUMER V (APIL-134): every validation attribute from the packed package, in the compiler and by the pre-compile
// runner, without and with each of the two validation properties; and the documented limits of a peer generator. The
// property cells are built as AOT-compatible libraries, so a trim or AOT warning fails them.
internal static class ValidationConsumers
{
    const string Validators = "ApiLite.Validators.g.cs";
    const string OpenApi = "ApiLite.OpenApi.g.cs";
    const string Collect = "void Collect";
    const string Gated = "minLength";
    // AC5: the validators read members directly. Reflection by name can be lost to trimming with no warning at all, so
    // the written text is checked besides the diagnostics.
    static readonly string[] Reflected = ["System.Reflection", ".GetType(", ".GetProperty("];

    internal static void Validation(ConsumerContext ctx)
    {
        var folder = Path.Combine(ctx.Root, "tests", "PackConsumer");
        var bodies = File.ReadAllText(Path.Combine(folder, "ValidationBodies.cs"));
        var plain = Cell(ctx, bodies, "v");
        var list = Cell(ctx, bodies, "v-list", "-p:ApiLiteValidationErrors=list");
        var published = Cell(ctx, bodies, "v-publish", "-p:ApiLitePublishValidation=true");
        // The two extra cells are cells only if their property reached the generators.
        if (Has(plain, Validators, Collect) || !Has(list, Validators, Collect))
            ctx.Failures.Add("CONSUMER_V_LIST Collect methods are not written by ApiLiteValidationErrors=list alone");
        if (Has(plain, OpenApi, Gated) || !Has(published, OpenApi, Gated))
            ctx.Failures.Add("CONSUMER_V_PUBLISH minLength is not published by ApiLitePublishValidation=true alone");
        Peer(ctx, folder);
    }

    // One property set, built in the compiler and by the runner: both green with no ApiLite diagnostic, and the same
    // files with the same bytes. The folder of the in-compiler build is returned.
    static string Cell(ConsumerContext ctx, string bodies, string name, params string[] properties)
    {
        var compiler = Consumer(ctx, name);
        var runner = Consumer(ctx, name + "-precompile");
        foreach (var dir in new[] { compiler, runner })
            File.WriteAllText(Path.Combine(dir, "ValidationBodies.cs"), bodies);
        string[] aot = ["-p:IsAotCompatible=true", .. properties];
        var built = Build(compiler, ctx.Cache, aot);
        var preCompiled = Build(runner, ctx.Cache, [.. aot, "-p:ApiLitePreCompile=true"]);
        Expect(ctx.Failures, $"V {name}", built, true);
        Expect(ctx.Failures, $"V {name}, ApiLitePreCompile=true", preCompiled, true);
        foreach (var found in Diagnostics(built.Output).Concat(Diagnostics(preCompiled.Output))
                     .Where(d => d.Code.StartsWith("APILITE", StringComparison.Ordinal) || d.Code == "AD0001"
                         || d.Code.StartsWith("IL2", StringComparison.Ordinal)
                         || d.Code.StartsWith("IL3", StringComparison.Ordinal)))
            ctx.Failures.Add($"CONSUMER_V_DIAGNOSTIC {name}: {found.Code} {found.Text}");
        foreach (var token in Reflected.Where(token => Has(compiler, Validators, token)))
            ctx.Failures.Add($"CONSUMER_V_REFLECTION {name}: {Validators} holds {token}");
        Equal(ctx.Failures, name, compiler, runner);
        return compiler;
    }

    static void Equal(List<string> failures, string name, string compiler, string runner)
    {
        var written = Generated(compiler).ToDictionary(f => Path.GetFileName(f)!, f => File.ReadAllBytes(f));
        // A build that failed early left no obj folder: that is a row below, not an exception here.
        var obj = Path.Combine(runner, "obj");
        var preCompiled = (Directory.Exists(obj) ? Directory.GetFiles(obj, "*.g.cs", SearchOption.AllDirectories) : [])
            .Where(f => f.Replace('\\', '/').Contains("/generated/Neemle.ApiLite.Generator/", StringComparison.Ordinal))
            .ToDictionary(f => Path.GetFileName(f)!, f => File.ReadAllBytes(f));
        if (!written.ContainsKey(Validators))
            failures.Add($"CONSUMER_V_EQUAL {name}: the in-compiler build wrote no {Validators}");
        foreach (var file in written.Keys.Union(preCompiled.Keys).Order(StringComparer.Ordinal))
            if (!written.TryGetValue(file, out var left) || !preCompiled.TryGetValue(file, out var right)
                || !left.AsSpan().SequenceEqual(right))
                failures.Add($"CONSUMER_V_EQUAL {name}: {file} differs between the compiler and the runner");
    }

    static bool Has(string dir, string file, string text) => Generated(dir)
        .Any(f => Path.GetFileName(f) == file && File.ReadAllText(f).Contains(text, StringComparison.Ordinal));

    // A peer adds [MinLength(3)] to an existing member and a new property with it: the build reports the new property
    // alone (APILITE031), and the running program accepts a one-character value of both.
    static void Peer(ConsumerContext ctx, string folder)
    {
        var dir = Consumer(ctx, "v-peer");
        var peer = Path.Combine(ctx.Work, "v-peer-generator");
        Directory.CreateDirectory(peer);
        File.WriteAllText(
            Path.Combine(peer, "Peer.csproj"),
            File.ReadAllText(Path.Combine(folder, "Peer", "Peer.csproj.template")).Replace("__ROSLYN__", ctx.Roslyn));
        File.Copy(
            Path.Combine(folder, "ValidationPeer", "ValidationPeerGenerator.cs"),
            Path.Combine(peer, "ValidationPeerGenerator.cs"));
        File.Copy(Path.Combine(dir, "nuget.config"), Path.Combine(peer, "nuget.config"));
        var component = Build(peer, ctx.Cache);
        var generator = Path.Combine(peer, "bin", "Release", "net10.0", "Peer.dll");
        if (component.Exit != 0 || !File.Exists(generator))
        {
            ctx.Failures.Add("CONSUMER_V_PEER the peer generator did not build:\n" + Tail(component.Output));
            return;
        }

        File.Copy(Path.Combine(folder, "ValidationPeerBodies.cs"), Path.Combine(dir, "ValidationPeerBodies.cs"));
        File.WriteAllText(
            Path.Combine(dir, "Directory.Build.props"),
            $"<Project><ItemGroup><Analyzer Include=\"{generator}\" /></ItemGroup></Project>");
        var built = Build(dir, ctx.Cache, "-p:OutputType=Exe");
        Expect(ctx.Failures, "V a peer generator adds validation attributes", built, true);
        if (built.Exit != 0) return;
        var found = Diagnostics(built.Output)
            .Where(d => d.Code.StartsWith("APILITE", StringComparison.Ordinal) || d.Code == "AD0001").ToList();
        if (found is not [{ Code: "APILITE031" }] || !found[0].Text.Contains("Extra", StringComparison.Ordinal))
            ctx.Failures.Add("CONSUMER_V_PEER not exactly one APILITE031 naming Extra: "
                + string.Join(" | ", found.Select(d => d.Code + " " + d.Text)));
        var run = ProcessRunner.Dotnet(
            dir, [Path.Combine("bin", "Release", "net10.0", "Consumer.dll")], TimeSpan.FromSeconds(60));
        if (run.Exit != 0) ctx.Failures.Add("CONSUMER_V_PEER the documented limits do not hold:\n" + Tail(run.Output));
        else Console.WriteLine("  consumer V peer limits: " + run.Output.Trim());
    }
}
