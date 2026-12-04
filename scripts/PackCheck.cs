#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
// Checks the packed Neemle.ApiLite package and runs the throwaway-consumer matrix against it.
//   dotnet run scripts/PackCheck.cs -- package <artifacts dir>   the package entries, the nuspec, then the consumer matrix
//   dotnet run scripts/PackCheck.cs -- demo-guard                 the demo consumes the package, not a project
//   dotnet run scripts/PackCheck.cs -- demo-guard-self-test       the demo guard refuses each planted bypass
// Exit code 0 when every check passed, 1 when one failed, 2 when the check could not run.
using System.Diagnostics;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;

var root = FindRoot();
return args.FirstOrDefault() switch
{
    "package" when args.Length == 2 => Package.Run(root, Path.GetFullPath(args[1])),
    "demo-guard" => DemoGuard.Report(DemoGuard.Check(Path.Combine(root, "demo"))),
    "demo-guard-self-test" => DemoGuard.SelfTest(),
    _ => Usage(),
};

static int Usage()
{
    Console.Error.WriteLine("usage: PackCheck.cs package <artifacts> | demo-guard | demo-guard-self-test");
    return 2;
}

static string FindRoot()
{
    for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "Neemle.ApiLite.slnx"))) return d.FullName;
    throw new DirectoryNotFoundException("run PackCheck.cs from inside the repository (no Neemle.ApiLite.slnx above the current directory)");
}

static class Package
{
    const string Id = "Neemle.ApiLite";
    static readonly string[] FamilyAssemblies =
        ["Neemle.ApiLite.Generator.dll", "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Runner.dll"];
    static readonly string[] RequiredEntries =
    [
        "analyzers/dotnet/cs/Neemle.ApiLite.Generator.dll",
        "lib/net10.0/Neemle.ApiLite.Runtime.dll",
        "buildTransitive/Neemle.ApiLite.props",
        "buildTransitive/Neemle.ApiLite.targets",
        "tools/runner/Neemle.ApiLite.Runner.dll",
        "tools/runner/Neemle.ApiLite.Runner.runtimeconfig.json",
        "README.md",
        "LICENSE",
    ];

    public static int Run(string root, string artifacts)
    {
        var failures = new List<string>();
        var packages = Directory.Exists(artifacts) ? Directory.GetFiles(artifacts, "*.nupkg") : [];
        if (packages.Length != 1 || !Path.GetFileName(packages[0]).StartsWith(Id + ".", StringComparison.Ordinal))
        {
            Console.WriteLine($"FAIL ONE_PACKAGE {artifacts} holds {packages.Length} nupkg file(s), expected exactly one {Id}.<version>.nupkg: "
                + string.Join(", ", packages.Select(Path.GetFileName)));
            return 1;
        }
        var nupkg = packages[0];
        var version = Path.GetFileNameWithoutExtension(nupkg)[(Id.Length + 1)..];
        var props = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        string Prop(string name) => props.Descendants(name).Select(e => e.Value).FirstOrDefault() ?? "";
        var composer = Prop("ApiLiteComposerVersion");
        var roslyn = Prop("ApiLiteRoslynVersion");
        var jsonLite = Prop("ApiLiteJsonLiteVersion");

        CheckEntries(nupkg, failures);
        CheckNuspec(nupkg, version, composer, roslyn, jsonLite, failures);
        JsonLite.Check(root, jsonLite, composer, failures);
        if (failures.Count == 0) Matrix.Run(root, nupkg, version, composer, roslyn, jsonLite, failures);

        foreach (var f in failures) Console.WriteLine("FAIL " + f);
        Console.WriteLine(failures.Count == 0
            ? $"PASS {Path.GetFileName(nupkg)}: one package, family assemblies only, Neemle.CSharpComposer {composer}, Microsoft.CodeAnalysis.CSharp {roslyn} and Neemle.JsonLite {jsonLite} (same Composer) declared and not embedded, consumer matrix green"
            : $"FAIL {failures.Count} check(s)");
        return failures.Count == 0 ? 0 : 1;
    }

    static void CheckEntries(string nupkg, List<string> failures)
    {
        using var zip = ZipFile.OpenRead(nupkg);
        var names = zip.Entries.Select(e => e.FullName).Where(n => !n.EndsWith('/')).ToList();
        foreach (var required in RequiredEntries)
            if (!names.Contains(required)) failures.Add($"MISSING_ENTRY {required}");
        foreach (var name in names)
        {
            var file = Path.GetFileName(name);
            if ((file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                && !FamilyAssemblies.Contains(file))
                failures.Add($"FOREIGN_ASSEMBLY {name}: only the package's own assemblies may ship; a dependency is declared, never copied in");
            if (file.EndsWith(".deps.json", StringComparison.Ordinal))
                failures.Add($"RUNNER_DEPS_JSON {name}: the runner ships no deps.json, it resolves its dependencies from the restored packages");
            if (file == "source.sha256") failures.Add($"STALE_ENTRY {name}");
        }
        var analyzers = names.Where(n => n.StartsWith("analyzers/", StringComparison.Ordinal)).ToList();
        if (analyzers.Count != 1) failures.Add("ANALYZER_FOLDER analyzers/ must hold the generator alone, holds: " + string.Join(", ", analyzers));
    }

    static void CheckNuspec(string nupkg, string version, string composer, string roslyn, string jsonLite, List<string> failures)
    {
        using var zip = ZipFile.OpenRead(nupkg);
        var entry = zip.Entries.Single(e => e.FullName.EndsWith(".nuspec", StringComparison.Ordinal));
        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        var ns = doc.Root!.GetDefaultNamespace();
        var meta = doc.Root.Element(ns + "metadata")!;
        string Meta(string name) => meta.Element(ns + name)?.Value ?? "";
        if (Meta("id") != Id) failures.Add($"NUSPEC_ID {Meta("id")}");
        if (Meta("version") != version) failures.Add($"NUSPEC_VERSION {Meta("version")} differs from the file name {version}");
        if (meta.Element(ns + "license") is not { } license || license.Attribute("type")?.Value != "expression" || license.Value != "MIT")
            failures.Add("NUSPEC_LICENSE the license must be the MIT expression");
        if (Meta("readme") != "README.md") failures.Add("NUSPEC_README the package readme must be README.md");
        var groups = meta.Element(ns + "dependencies")?.Elements(ns + "group").ToList() ?? [];
        var dependencies = groups.SelectMany(g => g.Elements(ns + "dependency")).ToList();
        if (groups.Count != 1 || groups[0].Attribute("targetFramework")?.Value != "net10.0")
            failures.Add("NUSPEC_GROUPS the dependencies must be one net10.0 group");
        var byId = dependencies.ToDictionary(d => d.Attribute("id")!.Value, StringComparer.Ordinal);
        foreach (var extra in byId.Keys.Where(k => k is not ("Neemle.CSharpComposer" or "Microsoft.CodeAnalysis.CSharp" or "Neemle.JsonLite")))
            failures.Add($"UNEXPECTED_DEPENDENCY {extra}: the package declares Neemle.CSharpComposer, Microsoft.CodeAnalysis.CSharp and Neemle.JsonLite only");
        Excludes(byId, "Neemle.CSharpComposer", composer, ["Runtime", "Build", "Native", "Analyzers", "BuildTransitive"], ["Compile"], failures);
        Excludes(byId, "Microsoft.CodeAnalysis.CSharp", roslyn, ["Runtime", "Build", "Native", "Analyzers", "BuildTransitive"], ["Compile"], failures);
        Excludes(byId, "Neemle.JsonLite", jsonLite, [], ["Compile", "Runtime", "Analyzers", "BuildTransitive"], failures);
        var frameworks = meta.Element(ns + "frameworkReferences")?.Descendants(ns + "frameworkReference").Select(f => f.Attribute("name")?.Value).ToList() ?? [];
        if (!frameworks.Contains("Microsoft.AspNetCore.App")) failures.Add("NUSPEC_FRAMEWORK the package must reference Microsoft.AspNetCore.App");
    }

    static void Excludes(Dictionary<string, XElement> byId, string id, string version, string[] mustExclude, string[] mustKeep, List<string> failures)
    {
        if (!byId.TryGetValue(id, out var dep)) { failures.Add($"MISSING_DEPENDENCY {id}: the package must declare it"); return; }
        if (dep.Attribute("version")?.Value != version) failures.Add($"DEPENDENCY_VERSION {id} {dep.Attribute("version")?.Value}, expected {version}");
        var excluded = (dep.Attribute("exclude")?.Value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var asset in mustExclude.Where(a => !excluded.Contains(a, StringComparer.OrdinalIgnoreCase)))
            failures.Add($"DEPENDENCY_ASSETS {id} does not exclude {asset} (exclude=\"{string.Join(",", excluded)}\")");
        foreach (var asset in mustKeep.Where(a => excluded.Contains(a, StringComparer.OrdinalIgnoreCase)))
            failures.Add($"DEPENDENCY_ASSETS {id} excludes {asset}, which the package needs");
    }
}

// Neemle.JsonLite is a declared dependency restored from nuget-local/ until it is published. Its emitter returns
// Neemle.CSharpComposer nodes the api.lite generator renders, so both must pin the same Composer: the package in
// nuget-local/ is the one checked, together with the provenance record beside it.
static class JsonLite
{
    public static void Check(string root, string version, string composer, List<string> failures)
    {
        var nupkg = Path.Combine(root, "nuget-local", $"Neemle.JsonLite.{version}.nupkg");
        if (!File.Exists(nupkg)) { failures.Add($"JSONLITE_PACKAGE {nupkg} is missing (ApiLiteJsonLiteVersion {version})"); return; }
        var source = Path.Combine(root, "nuget-local", "Neemle.JsonLite.source");
        var record = File.Exists(source)
            ? File.ReadAllLines(source).Select(l => l.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        if (record.GetValueOrDefault("version") != version)
            failures.Add($"JSONLITE_SOURCE {source} records version {record.GetValueOrDefault("version") ?? "(none)"}, expected {version}");
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(nupkg)));
        if (record.GetValueOrDefault("sha256") != sha)
            failures.Add($"JSONLITE_SOURCE {source} records sha256 {record.GetValueOrDefault("sha256") ?? "(none)"}, the package is {sha}");

        using var zip = ZipFile.OpenRead(nupkg);
        if (zip.GetEntry("analyzers/dotnet/cs/Neemle.JsonLite.Emit.dll") is null)
            failures.Add("JSONLITE_EMIT the Neemle.JsonLite package carries no analyzers/dotnet/cs/Neemle.JsonLite.Emit.dll for the generator to bind to");
        var entry = zip.Entries.Single(e => e.FullName.EndsWith(".nuspec", StringComparison.Ordinal));
        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        var ns = doc.Root!.GetDefaultNamespace();
        var pinned = doc.Descendants(ns + "dependency").FirstOrDefault(d => d.Attribute("id")?.Value == "Neemle.CSharpComposer")?.Attribute("version")?.Value;
        if (pinned != composer)
            failures.Add($"COMPOSER_LOCKSTEP Neemle.JsonLite {version} pins Neemle.CSharpComposer {pinned ?? "(none)"} and this repository pins {composer} (ApiLiteComposerVersion): the emitter's nodes would come from a Composer the generator was not built against");
        else Console.WriteLine($"  Neemle.JsonLite {version} pins Neemle.CSharpComposer {pinned}, the same as ApiLiteComposerVersion");
    }
}

static class Matrix
{
    public static void Run(string root, string nupkg, string version, string composer, string roslyn, string jsonLite, List<string> failures)
    {
        var work = Path.Combine(Path.GetTempPath(), "apilite-packcheck-" + Guid.NewGuid().ToString("N"));
        var feed = Path.Combine(work, "feed");
        var cache = Path.Combine(work, "packages");
        Directory.CreateDirectory(feed);
        File.Copy(nupkg, Path.Combine(feed, Path.GetFileName(nupkg)));
        try
        {
            var a = Consumer(root, work, feed, "a", version, "");
            Expect(failures, "A default reference", Build(a, cache), true);
            foreach (var hint in new[] { "ApiLite.Validators.g.cs", "ApiLite.OpenApi.g.cs", "ApiLite.JsonCodecs.g.cs" })
                if (!Generated(a).Any(f => Path.GetFileName(f) == hint)) failures.Add($"CONSUMER_A the default reference emitted no {hint} (generator, Composer or the json.lite emitter unreachable)");
            if (Directory.Exists(Path.Combine(a, "gen")) && Directory.GetFiles(Path.Combine(a, "gen"), "*.g.cs", SearchOption.AllDirectories)
                    .Any(f => f.Replace('\\', '/').Contains("/Neemle.JsonLite.Generator/", StringComparison.Ordinal)))
                failures.Add("CONSUMER_A the standalone json.lite generator emitted codecs beside the embedded emitter: an assembly must be served by one emitter");
            foreach (var dll in Directory.Exists(Path.Combine(a, "bin")) ? Directory.GetFiles(Path.Combine(a, "bin"), "*.dll", SearchOption.AllDirectories) : [])
                if (Path.GetFileName(dll).StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal))
                    failures.Add($"CONSUMER_A a compiler assembly reached the consumer's output: {Path.GetFileName(dll)}");

            var b = Consumer(root, work, feed, "b", version, "");
            Expect(failures, "B ApiLiteRuntimeOnly=true", Build(b, cache, "-p:ApiLiteRuntimeOnly=true"), true);
            if (Generated(b).Any()) failures.Add("CONSUMER_B ApiLiteRuntimeOnly=true still emitted generated files");

            var c = Consumer(root, work, feed, "c", version, "IncludeAssets=\"analyzers\"");
            var cRun = Build(c, cache);
            if (cRun.Exit == 0) failures.Add("CONSUMER_C an analyzer-only reference compiled although the runtime types are missing");
            else if (!Regex.IsMatch(cRun.Output, "error CS0(234|246|103)")) failures.Add("CONSUMER_C the analyzer-only consumer failed, but not on a missing runtime type:\n" + Tail(cRun.Output));
            else Console.WriteLine($"  consumer C IncludeAssets=analyzers: build exit {cRun.Exit} on a missing runtime type, as required");
            var f = Consumer(root, work, feed, "f", version, "");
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

            var d = Consumer(root, work, feed, "d", version, "");
            Expect(failures, "D ApiLitePreCompile=true", Build(d, cache, "-p:ApiLitePreCompile=true"), true);
            var dFiles = Directory.GetFiles(Path.Combine(d, "obj"), "*.g.cs", SearchOption.AllDirectories)
                .Where(f => f.Replace('\\', '/').Contains("/generated/Neemle.ApiLite.Generator/", StringComparison.Ordinal)).ToList();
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

            var g = Consumer(root, work, feed, "g", version, "");
            File.WriteAllText(Path.Combine(g, "Directory.Build.targets"),
                "<Project><Target Name=\"OtherLibraryComposerAnalyzer\" BeforeTargets=\"CoreCompile\" DependsOnTargets=\"ResolveReferences\"><ItemGroup>"
                + "<Analyzer Include=\"@(ReferencePath)\" Condition=\"'%(ReferencePath.NuGetPackageId)' == 'Neemle.CSharpComposer' And '%(ReferencePath.Filename)' == 'Neemle.CSharpComposer'\" />"
                + "</ItemGroup></Target></Project>");
            Expect(failures, "G a second library adds the same Composer analyzer path", Build(g, cache), true);
            if (!Generated(g).Any(f => Path.GetFileName(f) == "ApiLite.Validators.g.cs")) failures.Add("CONSUMER_G with the Composer path added twice the generator emitted nothing");

            var packageDir = Path.Combine(cache, "neemle.apilite", version.ToLowerInvariant());
            var runner = Path.Combine(packageDir, "tools", "runner", "Neemle.ApiLite.Runner.dll");
            var declared = new[]
            {
                LibDirectory(Path.Combine(cache, "microsoft.codeanalysis.csharp", roslyn)),
                LibDirectory(Path.Combine(cache, "microsoft.codeanalysis.common", roslyn)),
                LibDirectory(Path.Combine(cache, "neemle.csharpcomposer", composer)),
                Path.Combine(cache, "neemle.jsonlite", jsonLite.ToLowerInvariant(), "analyzers", "dotnet", "cs"),
                Path.Combine(packageDir, "analyzers", "dotnet", "cs"),
            };
            foreach (var dir in declared.Where(dir => !Directory.Exists(dir))) failures.Add($"RUNNER_PROBE the restored directory {dir} does not exist");
            var selfTest = Dotnet(work, [runner, "--self-test"], ("APILITE_RUNNER_PROBE", string.Join(Path.PathSeparator, declared)));
            if (selfTest.Exit != 0 || !selfTest.Output.Contains("self-test PASS", StringComparison.Ordinal))
                failures.Add("RUNNER_DECLARED the packed runner's self-test against the declared compiler failed:\n" + Tail(selfTest.Output));

            var sdkCompiler = SdkCompilerDirectory(work);
            if (sdkCompiler is null) failures.Add("RUNNER_SDK the SDK's own compiler directory was not found");
            else
            {
                var sdk = Dotnet(work, [runner, "--self-test"], ("APILITE_RUNNER_PROBE", string.Join(Path.PathSeparator, new[] { sdkCompiler }.Concat(declared.Skip(2)))));
                if (sdk.Exit != 0 || !sdk.Output.Contains("self-test PASS", StringComparison.Ordinal))
                    failures.Add($"RUNNER_SDK the packed runner's self-test against the SDK compiler ({sdkCompiler}) failed:\n" + Tail(sdk.Output));
                else Console.WriteLine($"  runner self-test passed against the SDK compiler in {sdkCompiler}");
            }

            var none = Dotnet(work, [runner, Path.Combine(work, "none-out"), Path.Combine(work, "none-sources.txt"), Path.Combine(work, "none-refs.txt")], ("APILITE_RUNNER_PROBE", ""));
            if (none.Exit != 1 || !none.Output.Contains("PRECOMPILE006", StringComparison.Ordinal) || none.Output.Contains("Unhandled exception", StringComparison.Ordinal))
                failures.Add("RUNNER_NEGATIVE without the compiler the runner must stop with error PRECOMPILE006 and exit 1, not abort:\n" + Tail(none.Output));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    static string Consumer(string root, string work, string feed, string name, string version, string assets)
    {
        var dir = Path.Combine(work, name);
        Directory.CreateDirectory(dir);
        var template = File.ReadAllText(Path.Combine(root, "tests", "PackConsumer", "Consumer.csproj.template"));
        File.WriteAllText(Path.Combine(dir, "Consumer.csproj"), template.Replace("__VERSION__", version).Replace("__ASSETS__", assets));
        File.Copy(Path.Combine(root, "tests", "PackConsumer", "Probe.cs"), Path.Combine(dir, "Probe.cs"));
        File.WriteAllText(Path.Combine(dir, "nuget.config"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><configuration><packageSources><clear />"
            + $"<add key=\"fresh\" value=\"{feed}\" /><add key=\"jsonlite\" value=\"{Path.Combine(root, "nuget-local")}\" /><add key=\"nuget.org\" value=\"https://api.nuget.org/v3/index.json\" />"
            + "</packageSources><packageSourceMapping><packageSource key=\"fresh\"><package pattern=\"Neemle.ApiLite\" /></packageSource>"
            + "<packageSource key=\"jsonlite\"><package pattern=\"Neemle.JsonLite\" /></packageSource>"
            + "<packageSource key=\"nuget.org\"><package pattern=\"*\" /></packageSource></packageSourceMapping></configuration>");
        return dir;
    }

    static IEnumerable<string> Generated(string dir)
    {
        var gen = Path.Combine(dir, "gen");
        return Directory.Exists(gen)
            ? Directory.GetFiles(gen, "*.g.cs", SearchOption.AllDirectories).Where(f => f.Replace('\\', '/').Contains("/Neemle.ApiLite.Generator/", StringComparison.Ordinal))
            : [];
    }

    static (int Exit, string Output) Build(string dir, string cache, params string[] extra) =>
        Dotnet(dir, ["build", "-c", "Release", "-v", "q", "--nologo", "-p:UseSharedCompilation=false", "-nodeReuse:false", .. extra], ("NUGET_PACKAGES", cache));

    static void Expect(List<string> failures, string row, (int Exit, string Output) run, bool succeed)
    {
        if ((run.Exit == 0) != succeed) failures.Add($"CONSUMER {row}: build exit {run.Exit}\n" + Tail(run.Output));
        else Console.WriteLine($"  consumer {row}: build exit {run.Exit}");
    }

    static string LibDirectory(string packageRoot)
    {
        var lib = Path.Combine(packageRoot, "lib");
        foreach (var tfm in new[] { "net10.0", "net9.0", "net8.0", "net7.0", "net6.0", "netstandard2.0" })
            if (Directory.Exists(Path.Combine(lib, tfm))) return Path.Combine(lib, tfm);
        return Path.Combine(lib, "missing");
    }

    static string? SdkCompilerDirectory(string work)
    {
        var list = Dotnet(work, ["--list-sdks"]);
        foreach (var line in list.Output.Split('\n').Reverse())
        {
            var m = Regex.Match(line, @"^(\S+) \[(.+)\]");
            if (!m.Success) continue;
            var dir = Path.Combine(m.Groups[2].Value, m.Groups[1].Value, "Roslyn", "bincore");
            if (File.Exists(Path.Combine(dir, "Microsoft.CodeAnalysis.CSharp.dll"))) return dir;
        }
        return null;
    }

    static string Tail(string text) => string.Join("\n", text.Split('\n').TakeLast(30));

    public static (int Exit, string Output) Dotnet(string dir, string[] arguments, params (string Key, string Value)[] environment)
    {
        var psi = new ProcessStartInfo("dotnet") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        foreach (var (key, value) in environment) psi.Environment[key] = value;
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        p.WaitForExit();
        return (p.ExitCode, stdout.Result + stderr.Result);
    }
}

static class DemoGuard
{
    public static List<string> Check(string demo)
    {
        var findings = new List<string>();
        var projects = Directory.Exists(demo) ? Directory.GetFiles(demo, "*.csproj", SearchOption.AllDirectories) : [];
        if (projects.Length != 1) { findings.Add($"DEMO_PROJECTS the demo folder holds {projects.Length} project file(s), expected one"); return findings; }
        var project = XDocument.Load(projects[0]);
        var packageRefs = project.Descendants("PackageReference").Select(e => e.Attribute("Include")?.Value).ToList();
        if (packageRefs.Count != 1 || packageRefs[0] != "Neemle.ApiLite")
            findings.Add("DEMO_PACKAGE the demo must reference exactly one package, Neemle.ApiLite; it references: " + string.Join(", ", packageRefs));
        if (project.Descendants("ProjectReference").Any()) findings.Add("DEMO_PROJECT_REFERENCE the demo must consume the package, not a project");
        if (project.Descendants("Reference").Any()) findings.Add("DEMO_ASSEMBLY_REFERENCE the demo must consume the package, not an assembly file");
        foreach (var binding in project.Descendants().Where(e => e.Name.LocalName.StartsWith("ApiLite", StringComparison.Ordinal)))
            findings.Add($"DEMO_BINDING_PROPERTY {binding.Name.LocalName}: the demo runs on the library defaults, with no ApiLite build property");
        foreach (var file in Directory.GetFiles(demo, "*", SearchOption.AllDirectories).Where(f => !f.Contains("/bin/") && !f.Contains("/obj/")))
        {
            if (file.EndsWith(".sh", StringComparison.Ordinal)) findings.Add($"DEMO_SHELL {Path.GetRelativePath(demo, file)}: the demo runs with dotnet alone");
            if (!Regex.IsMatch(file, @"\.(cs|csproj|props|targets|md|json)$")) continue;
            var text = File.ReadAllText(file);
            if (Regex.IsMatch(text, @"(?:\.\./){2,}|\.\.\\\.\.\\")) findings.Add($"DEMO_ESCAPE {Path.GetRelativePath(demo, file)} reaches outside the repository");
            if (Regex.IsMatch(text, @"Include=""[^""]*src[/\\]")) findings.Add($"DEMO_SOURCE_INCLUDE {Path.GetRelativePath(demo, file)} compiles library sources");
        }
        return findings;
    }

    public static int Report(List<string> findings)
    {
        foreach (var f in findings) Console.WriteLine("FAIL " + f);
        Console.WriteLine(findings.Count == 0 ? "PASS demo guard: one PackageReference to Neemle.ApiLite, no project or assembly reference, no ApiLite build property, no shell script" : $"FAIL {findings.Count} finding(s)");
        return findings.Count == 0 ? 0 : 1;
    }

    public static int SelfTest()
    {
        var bad = new List<string>();
        var cases = new (string Name, string Project, string? Extra, string Expected)[]
        {
            ("a project reference", "<Project><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /><ProjectReference Include=\"x.csproj\" /></ItemGroup></Project>", null, "DEMO_PROJECT_REFERENCE"),
            ("a second package", "<Project><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /><PackageReference Include=\"Other\" /></ItemGroup></Project>", null, "DEMO_PACKAGE"),
            ("no package", "<Project><ItemGroup /></Project>", null, "DEMO_PACKAGE"),
            ("an assembly reference", "<Project><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /><Reference Include=\"x.dll\" /></ItemGroup></Project>", null, "DEMO_ASSEMBLY_REFERENCE"),
            ("a shell script", "<Project><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /></ItemGroup></Project>", "run.sh", "DEMO_SHELL"),
            ("a path out of the repository", "<Project><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /><Compile Include=\"../../x.cs\" /></ItemGroup></Project>", null, "DEMO_ESCAPE"),
            ("library sources compiled in", "<Project><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /><Compile Include=\"src/x.cs\" /></ItemGroup></Project>", null, "DEMO_SOURCE_INCLUDE"),
            ("a binding property", "<Project><PropertyGroup><ApiLiteApiHelpers>X.Http</ApiLiteApiHelpers></PropertyGroup><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /></ItemGroup></Project>", null, "DEMO_BINDING_PROPERTY"),
        };
        foreach (var (name, project, extra, expected) in cases)
        {
            var dir = Path.Combine(Path.GetTempPath(), "apilite-demoguard-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "Demo.csproj"), project);
                if (extra is not null) File.WriteAllText(Path.Combine(dir, extra), "echo\n");
                var findings = Check(dir);
                if (!findings.Any(f => f.StartsWith(expected, StringComparison.Ordinal))) bad.Add($"{name}: expected {expected}, got [{string.Join("; ", findings)}]");
            }
            finally { Directory.Delete(dir, true); }
        }
        var clean = Path.Combine(Path.GetTempPath(), "apilite-demoguard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(clean);
        try
        {
            File.WriteAllText(Path.Combine(clean, "Demo.csproj"), "<Project><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /></ItemGroup></Project>");
            if (Check(clean).Count != 0) bad.Add("a clean demo was refused");
        }
        finally { Directory.Delete(clean, true); }
        foreach (var b in bad) Console.WriteLine("FAIL " + b);
        Console.WriteLine(bad.Count == 0 ? $"PASS demo guard self-test: {cases.Length} planted bypasses refused, a clean demo accepted" : $"FAIL demo guard self-test: {bad.Count}");
        return bad.Count == 0 ? 0 : 1;
    }
}
