#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
// Checks the packed Neemle.ApiLite package and runs the throwaway-consumer matrix against it.
//   dotnet run scripts/PackCheck.cs -- package <artifacts dir>   the package entries, the nuspec, the generator
//                                                                 assembly's contract (with its self-test), then
//                                                                 the consumer matrix
//   dotnet run scripts/PackCheck.cs -- demo-guard                 the demo consumes the package, not a project
//   dotnet run scripts/PackCheck.cs -- demo-guard-self-test       the demo guard refuses each planted bypass
// Exit code 0 when every check passed, 1 when one failed, 2 when the check could not run.
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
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
        GeneratorDll.CheckPacked(nupkg, failures);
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

// APIL-45: the packed analyzers/dotnet/cs/Neemle.ApiLite.Generator.dll must still hold the analyzer of the peer-added
// member diagnostic and the generator of the manifest it compares with, each with its attribute: without
// [DiagnosticAnalyzer] the compiler never runs the analyzer, without [Generator] it never writes the manifest, and a
// build is green either way. The dll is read by METADATA (no load). The type name and the attribute are checked
// separately, so a rename and a dropped attribute are told apart. The self-test plants each failure in a copy of the
// real dll (a same-length rename of the type name or of the attribute's name in the metadata strings), so the pass on
// the real dll is proved against a background of failures.
static class GeneratorDll
{
    const string Entry = "analyzers/dotnet/cs/Neemle.ApiLite.Generator.dll";
    const string Namespace = "Neemle.ApiLite.Generator";
    const string Analyzer = "PeerAddedMemberAnalyzer";
    const string AnalyzerAttribute = "DiagnosticAnalyzerAttribute";
    const string Manifest = "SeenMembersGenerator";
    const string ManifestAttribute = "GeneratorAttribute";

    public static void CheckPacked(string nupkg, List<string> failures)
    {
        using var zip = ZipFile.OpenRead(nupkg);
        if (zip.GetEntry(Entry) is not { } entry) return; // MISSING_ENTRY already says so
        using var stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var dll = copy.ToArray();
        var real = Check(dll);
        failures.AddRange(real);
        // The planted samples are made from the real assembly's own names: a real assembly that already fails has no
        // such names to rename, and its failure is the report.
        if (real.Count == 0) SelfTest(dll, failures);
    }

    public static List<string> Check(byte[] dll)
    {
        var failures = new List<string>();
        using var pe = new PEReader(new MemoryStream(dll));
        if (!pe.HasMetadata)
        {
            failures.Add($"ANALYZER_PRESENT {Entry} holds no metadata");
            failures.Add($"MANIFEST_GENERATOR_PRESENT {Entry} holds no metadata");
            return failures;
        }
        var md = pe.GetMetadataReader();
        Require(md, Analyzer, "Microsoft.CodeAnalysis.Diagnostics", AnalyzerAttribute, "[DiagnosticAnalyzer]",
            "ANALYZER_PRESENT", failures);
        Require(md, Manifest, "Microsoft.CodeAnalysis", ManifestAttribute, "[Generator]",
            "MANIFEST_GENERATOR_PRESENT", failures);
        return failures;
    }

    static void Require(
        MetadataReader md, string type, string attributeNamespace, string attribute, string shown, string code,
        List<string> failures)
    {
        var found = false;
        foreach (var handle in md.TypeDefinitions)
        {
            var definition = md.GetTypeDefinition(handle);
            if (md.GetString(definition.Namespace) != Namespace || md.GetString(definition.Name) != type) continue;
            found = true;
            var carries = definition.GetCustomAttributes().Select(md.GetCustomAttribute)
                .Any(a => AttributeIs(md, a.Constructor, attributeNamespace, attribute));
            if (!carries) failures.Add($"{code} {Namespace}.{type} is in the packed assembly but carries no {shown}");
        }
        if (!found) failures.Add($"{code} the packed assembly holds no type {Namespace}.{type}");
    }

    static bool AttributeIs(MetadataReader md, EntityHandle constructor, string attributeNamespace, string name)
    {
        EntityHandle owner = constructor.Kind switch
        {
            HandleKind.MemberReference => md.GetMemberReference((MemberReferenceHandle)constructor).Parent,
            HandleKind.MethodDefinition =>
                md.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType(),
            _ => default,
        };
        switch (owner.Kind)
        {
            case HandleKind.TypeReference:
                var reference = md.GetTypeReference((TypeReferenceHandle)owner);
                return md.GetString(reference.Namespace) == attributeNamespace && md.GetString(reference.Name) == name;
            case HandleKind.TypeDefinition:
                var definition = md.GetTypeDefinition((TypeDefinitionHandle)owner);
                return md.GetString(definition.Namespace) == attributeNamespace
                    && md.GetString(definition.Name) == name;
            default:
                return false;
        }
    }

    // A copy of the dll in which every occurrence of the ASCII text is replaced by the same-length text ending in x.
    static byte[] Rename(byte[] dll, string text)
    {
        var bytes = (byte[])dll.Clone();
        var needle = Encoding.ASCII.GetBytes(text);
        var renamed = Encoding.ASCII.GetBytes(text[..^1] + "x");
        var count = 0;
        for (var i = 0; i + needle.Length <= bytes.Length; i++)
        {
            if (!bytes.AsSpan(i, needle.Length).SequenceEqual(needle)) continue;
            renamed.CopyTo(bytes, i);
            count++;
            i += needle.Length - 1;
        }
        if (count == 0)
            throw new InvalidOperationException($"the packed assembly holds no '{text}' to plant a sample from");
        return bytes;
    }

    static void SelfTest(byte[] dll, List<string> failures)
    {
        var bad = new List<string>();
        var cases = new (string Name, byte[] Sample, string Code, string Other, string Message)[]
        {
            ("the analyzer without its attribute", Rename(dll, AnalyzerAttribute), "ANALYZER_PRESENT",
                "MANIFEST_GENERATOR_PRESENT", "carries no [DiagnosticAnalyzer]"),
            ("the attribute on another type name", Rename(dll, Analyzer), "ANALYZER_PRESENT",
                "MANIFEST_GENERATOR_PRESENT", "holds no type"),
            ("neither the type nor the attribute", Rename(Rename(dll, Analyzer), AnalyzerAttribute), "ANALYZER_PRESENT",
                "MANIFEST_GENERATOR_PRESENT", "holds no type"),
            ("the generator without its attribute", Rename(dll, ManifestAttribute), "MANIFEST_GENERATOR_PRESENT",
                "ANALYZER_PRESENT", "carries no [Generator]"),
            ("the attribute on another generator name", Rename(dll, Manifest), "MANIFEST_GENERATOR_PRESENT",
                "ANALYZER_PRESENT", "holds no type"),
            ("neither the generator nor the attribute", Rename(Rename(dll, Manifest), ManifestAttribute),
                "MANIFEST_GENERATOR_PRESENT", "ANALYZER_PRESENT", "holds no type"),
        };
        foreach (var (name, sample, code, other, message) in cases)
        {
            var found = Check(sample);
            if (!found.Any(f => f.StartsWith(code + " ", StringComparison.Ordinal)
                    && f.Contains(message, StringComparison.Ordinal)))
                bad.Add($"{name}: expected {code} ({message}), got [{string.Join("; ", found)}]");
            if (found.Any(f => f.StartsWith(other + " ", StringComparison.Ordinal)))
                bad.Add($"{name}: {other} fired as well, the two checks are not separate");
        }
        foreach (var b in bad) failures.Add("GENERATOR_SELF_TEST " + b);
        if (bad.Count == 0)
            Console.WriteLine($"  generator assembly contract self-test: {cases.Length} planted failures refused, "
                + "the real assembly accepted");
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
            AnalyzerProbe(d, withoutComposer: false);
            var dRun = Build(d, cache, "-p:ApiLitePreCompile=true");
            Expect(failures, "D ApiLitePreCompile=true", dRun, true);
            var dFiles = Directory.GetFiles(Path.Combine(d, "obj"), "*.g.cs", SearchOption.AllDirectories)
                .Where(f => f.Replace('\\', '/').Contains("/generated/Neemle.ApiLite.Generator/", StringComparison.Ordinal)).ToList();

            // APIL-53: under ApiLitePreCompile the package's analyzer assembly stays in the compiler's analyzer list,
            // and the generators in it stand down: the compiler writes no file, the runner's are the only ones.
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

            // The analyzer reads a manifest and a shared predicate and nothing that writes C#: it must load and
            // run in a compiler that is not given the Composer analyzer path the package adds.
            var dBare = Consumer(root, work, feed, "d-nocomposer", version, "");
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

            // APIL-44 FULL round 1 reviewer arm, admitted unchanged (wrapped in a block only)
            {
foreach (var value in new[] { "yes", "on" })
{
    var alias = Consumer(
        root, work, feed, "d-alias-" + value, version, "");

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

            // APIL-44 FULL round 2 reviewer arm (F6), admitted unchanged (wrapped in a block only)
            {
    var late = Consumer(root, work, feed, "d-late", version, "");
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
            // APIL-44 (DEV-authored): ApiLitePreCompile is an MSBuild property only. The key in a .globalconfig, with
            // either value, fails the build with PRECOMPILE007 before the compiler runs (no silent empty build, no
            // output twice); a build with no such file is the control (consumers A to G), and the file the SDK
            // generates from the property under pre-compile (consumer D) is not refused.
            // The key is refused with either separator an analyzer-config file accepts: = and :.
            foreach (var (separator, name) in new[] { (" = ", "eq"), (":", "colon") })
            foreach (var configured in new[] { "true", "false" })
            {
                var guarded = Consumer(root, work, feed, $"d-guard-{name}-{configured}", version, "");
                File.WriteAllText(Path.Combine(guarded, ".globalconfig"),
                    "is_global = true\nglobal_level = 1000000\n"
                    + $"build_property.ApiLitePreCompile{separator}{configured}\n");
                var guardRun = Build(guarded, cache);
                if (guardRun.Exit == 0 || !guardRun.Output.Contains("error PRECOMPILE007", StringComparison.Ordinal))
                    failures.Add("CONSUMER_D_GLOBALCONFIG a .globalconfig that sets "
                        + $"build_property.ApiLitePreCompile{separator}{configured} "
                        + $"did not fail the build with PRECOMPILE007 (exit {guardRun.Exit}):\n"
                        + Tail(guardRun.Output));
                else Console.WriteLine("  consumer D .globalconfig with "
                    + $"build_property.ApiLitePreCompile{separator}{configured}: refused with PRECOMPILE007");
            }

            // APIL-44 (DEV-authored): the package hands ApiLitePreCompile to the compiler through the SDK-generated
            // editorconfig. Without it a pre-compile build would have the runner and the compiler write the same
            // files, so it fails with PRECOMPILE008 and not with duplicate declarations; the same property alone,
            // without pre-compile is not refused by this check (that build already fails on its own, before this
            // change, because the standalone json.lite generator is not told to stand down either).
            var noConfig = Consumer(root, work, feed, "d-no-sdk-config", version, "");
            var noConfigRun = Build(
                noConfig, cache, "-p:ApiLitePreCompile=true", "-p:GenerateMSBuildEditorConfigFile=false");
            if (noConfigRun.Exit == 0 || !noConfigRun.Output.Contains("error PRECOMPILE008", StringComparison.Ordinal)
                || noConfigRun.Output.Contains("CS0111", StringComparison.Ordinal)
                || noConfigRun.Output.Contains("CS0101", StringComparison.Ordinal))
                failures.Add("CONSUMER_D_NO_SDK_CONFIG pre-compile without the generated editorconfig did not "
                    + $"fail with PRECOMPILE008 alone (exit {noConfigRun.Exit}):\n" + Tail(noConfigRun.Output));
            else Console.WriteLine("  consumer D without the generated editorconfig: refused with PRECOMPILE008");
            var noConfigPlain = Consumer(root, work, feed, "d-no-sdk-config-plain", version, "");
            var plainRun = Build(noConfigPlain, cache, "-p:GenerateMSBuildEditorConfigFile=false");
            if (plainRun.Output.Contains("PRECOMPILE008", StringComparison.Ordinal))
                failures.Add("CONSUMER_D_NO_SDK_CONFIG PRECOMPILE008 was raised without ApiLitePreCompile");

            // TL h1 reviewer arms, unchanged
{
    var consumer = Consumer(root, work, feed, "d-config-disabled", version, "");
    var run = Build(consumer, cache,
        "-p:ApiLitePreCompile=true",
        "-p:GenerateMSBuildEditorConfigFile=disabled");

    if (run.Exit == 0 ||
        !run.Output.Contains("error PRECOMPILE008", StringComparison.Ordinal))
        failures.Add("CONSUMER_D_CONFIG_DISABLED expected PRECOMPILE008:\n"
            + Tail(run.Output));
}

foreach (var (property, configured) in new[]
{
    ("false", "true"),
    ("true", "false"),
})
{
    var consumer = Consumer(root, work, feed,
        "d-global-mixed-" + property, version, "");

    File.WriteAllText(Path.Combine(consumer, ".globalconfig"),
        "is_global = true\r\n"
        + "global_level = 1000000\r\n"
        + "\tBuIlD_PrOpErTy.ApIlItEpReCoMpIlE\t=\t"
        + configured + "\r\n");

    var run = Build(consumer, cache, "-p:ApiLitePreCompile=" + property);
    if (run.Exit == 0 ||
        !run.Output.Contains("error PRECOMPILE007", StringComparison.Ordinal))
        failures.Add("CONSUMER_D_GLOBAL_MIXED expected PRECOMPILE007 for "
            + property + "/" + configured + ":\n" + Tail(run.Output));
}

            // TL i1 reviewer arms, unchanged (the CONSUMER_D_LATER_PROPERTY arm was not reproduced and is not carried)
{
    var consumer = Consumer(root, work, feed, "d-explicit-config", version, "");
    File.WriteAllText(Path.Combine(consumer, "external.globalconfig"),
        "is_global = true\n"
        + "global_level = 1000000\n"
        + "build_property.ApiLitePreCompile = true\n");
    File.WriteAllText(Path.Combine(consumer, "Directory.Build.targets"), """
        <Project>
          <ItemGroup>
            <EditorConfigFiles Include="$(MSBuildProjectDirectory)/external.globalconfig" />
          </ItemGroup>
        </Project>
        """);

    var run = Build(consumer, cache);
    if (run.Exit == 0 ||
        !run.Output.Contains("error PRECOMPILE007", StringComparison.Ordinal))
        failures.Add("CONSUMER_D_EXPLICIT_CONFIG expected PRECOMPILE007:\n"
            + Tail(run.Output));
}

{
    var consumer = Consumer(root, work, feed, "d-flip-output", version, "");
    var on = Build(consumer, cache,
        "-p:ApiLitePreCompile=true",
        "-p:ApiLitePreCompileOutputPath=precompiled");
    if (on.Exit != 0)
        failures.Add("CONSUMER_D_FLIP_OUTPUT setup failed:\n" + Tail(on.Output));

    var off = Build(consumer, cache,
        "-p:ApiLitePreCompile=false",
        "-p:ApiLitePreCompileOutputPath=precompiled");
    if (off.Exit != 0)
        failures.Add("CONSUMER_D_FLIP_OUTPUT expected a green build after "
            + "switching off pre-compile:\n" + Tail(off.Output));
}

// DEV control: the mode on twice with the output directory inside the project stays green.
{
    var twice = Consumer(root, work, feed, "d-on-twice", version, "");
    foreach (var attempt in new[] { 1, 2 })
    {
        var again = Build(twice, cache,
            "-p:ApiLitePreCompile=true",
            "-p:ApiLitePreCompileOutputPath=precompiled");
        if (again.Exit != 0)
            failures.Add($"CONSUMER_D_FLIP_OUTPUT control: pre-compile on, build {attempt} of 2, failed:\n"
                + Tail(again.Output));
    }
}

            // APIL-53 FULL round 1 reviewer arm, admitted unchanged (wrapped in a block only)
            {
var strictBare = Consumer(
    root, work, feed, "d-nocomposer-strict", version, "");
AnalyzerProbe(strictBare, withoutComposer: true);

var strictRun = Build(
    strictBare, cache, "-p:ApiLitePreCompile=true", "-warnaserror");

Clean(
    failures,
    "CONSUMER_D_ANALYZER_NEEDS_COMPOSER",
    "pre-compile without Composer, with warnings promoted",
    strictRun);

            }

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

            PeerAdded(root, work, feed, cache, version, roslyn, failures);
            Materialized(root, work, feed, cache, version, failures);
            UncheckedPragma(root, work, feed, cache, version, failures);

            // APIL-53 FULL round 2 reviewer arm (F3), admitted unchanged (wrapped in a block only)
            {
    var combined = Consumer(
        root, work, feed, "b-precompile-runtimeonly", version, "");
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
        catch (ConsumerBuildDeadline expired)
        {
            failures.Add(expired.Message);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    const string PeerRest = "PeerRestBody";
    const string PeerTool = "PeerToolShape";
    const string PeerNamespace = "PackConsumer.Peered";

    // One compiler diagnostic as the build prints it: file name, line, column, kind, code and message.
    sealed record Diag(string File, int Line, int Column, string Kind, string Code, string Text);

    // CONSUMER I (APIL-46), the real compiler in default mode: a synthetic peer GENERATOR (tests/PackConsumer/Peer, a
    // net10.0 Roslyn component of no real library) adds one public property to a partial REST body and a partial
    // [McpTool] body shape in the SAME compiler run as the ApiLite generators. The analyzer of the package must report
    // APILITE031 once per type, at the type's SOURCE declaration (the compiler appends the peer's trees after the
    // source trees), the message must name the member, a promoted APILITE031 must fail the build with that diagnostic
    // alone, and #pragma / .editorconfig must each make the build clean.
    static void PeerAdded(
        string root, string work, string feed, string cache, string version, string roslyn, List<string> failures)
    {
        var folder = Path.Combine(root, "tests", "PackConsumer");
        var peer = Path.Combine(work, "i-peer");
        Directory.CreateDirectory(peer);
        File.WriteAllText(
            Path.Combine(peer, "Peer.csproj"),
            File.ReadAllText(Path.Combine(folder, "Peer", "Peer.csproj.template")).Replace("__ROSLYN__", roslyn));
        File.Copy(Path.Combine(folder, "Peer", "PeerGenerator.cs"), Path.Combine(peer, "PeerGenerator.cs"));
        var i = Consumer(root, work, feed, "i", version, "");
        File.Copy(Path.Combine(i, "nuget.config"), Path.Combine(peer, "nuget.config"));
        var built = Build(peer, cache);
        var generator = Path.Combine(peer, "bin", "Release", "net10.0", "Peer.dll");
        if (built.Exit != 0 || !File.Exists(generator))
        {
            failures.Add($"CONSUMER_I_PEER the peer generator did not build (exit {built.Exit}):\n"
                + Tail(built.Output));
            return;
        }
        var bodies = File.ReadAllText(Path.Combine(folder, "PeerBodies.cs"));

        // The consumer's sources, the peer generator as an analyzer of it, and optionally an .editorconfig.
        string Variant(string dir, string source, string? editorconfig = null)
        {
            File.WriteAllText(Path.Combine(dir, "PeerBodies.cs"), source);
            File.WriteAllText(
                Path.Combine(dir, "Directory.Build.props"),
                $"<Project><ItemGroup><Analyzer Include=\"{generator}\" /></ItemGroup></Project>");
            if (editorconfig is not null) File.WriteAllText(Path.Combine(dir, ".editorconfig"), editorconfig);
            return dir;
        }

        // Default mode: one APILITE031 per type, at the source declaration, naming the member, and nothing else.
        Variant(i, bodies);
        var run = Build(i, cache);
        Expect(failures, "I a peer generator adds a member, default mode", run, true);
        var found = Diagnostics(run.Output);
        PeerRan(failures, i, "default mode");
        foreach (var other in found.Where(d => d.Code != "APILITE031"))
            failures.Add($"CONSUMER_I_OTHER default mode reported {other.Code} besides APILITE031: {other.Text}");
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

        // APILITE031 promoted to an error: the build fails, with that diagnostic only.
        var promoted = Build(Variant(Consumer(root, work, feed, "i-warnaserror", version, ""), bodies), cache,
            "-p:WarningsAsErrors=APILITE031");
        var reported = Diagnostics(promoted.Output);
        if (promoted.Exit == 0) failures.Add("CONSUMER_I_WARNASERROR the build succeeded with APILITE031 an error");
        else if (reported.Count != 2 || reported.Any(d => d.Kind != "error" || d.Code != "APILITE031"))
            failures.Add("CONSUMER_I_WARNASERROR the failed build is not exactly the two APILITE031 errors:\n"
                + Tail(promoted.Output));
        else Console.WriteLine("  consumer I APILITE031 promoted to an error: failed on its two errors alone");

        // A #pragma before each declaration and an .editorconfig severity of none each leave the build clean.
        var withPragma = bodies.Replace("[PeerExtends]", "#pragma warning disable APILITE031\n[PeerExtends]");
        var pragma = Variant(Consumer(root, work, feed, "i-pragma", version, ""), withPragma);
        Clean(failures, "CONSUMER_I_PRAGMA", "#pragma warning disable APILITE031", Build(pragma, cache));
        PeerRan(failures, pragma, "pragma");
        var editorconfig = "root = true\n[*.cs]\ndotnet_diagnostic.APILITE031.severity = none\n";
        var config = Variant(Consumer(root, work, feed, "i-editorconfig", version, ""), bodies, editorconfig);
        Clean(failures, "CONSUMER_I_EDITORCONFIG", "an .editorconfig severity of none", Build(config, cache));
        PeerRan(failures, config, "editorconfig");

        PeerAddedModes(root, work, feed, cache, version, generator, bodies, i, (dir, source) => Variant(dir, source),
            failures);
    }

    // CONSUMER J (APIL-55), the same synthetic in-compiler peer generator under the other build modes.
    //   ApiLitePreCompile=true: the ApiLite generators stand down in the compiler and the runner wrote the files, but
    //   the peer still adds its member in the compiler run, so the analyzer (which stays) reports exactly one
    //   APILITE031 per type at the source declaration against the manifest the runner wrote (CONSUMER_J_COUNT); the
    //   runner's files equal the files of the default-mode build apart from location (CONSUMER_J_EQUAL); what the
    //   runner itself prints is what it prints with no peer in the build, for one diagnostic it really prints
    //   (CONSUMER_J_RUNNER).
    //   ApiLiteRuntimeOnly=true, and a project that gets the package through another project, with the peer present:
    //   no APILITE031, no analyzer exception and no generated file (CONSUMER_J_RUNTIMEONLY).
    static void PeerAddedModes(
        string root, string work, string feed, string cache, string version, string generator, string bodies,
        string defaultMode, Func<string, string, string> variant, List<string> failures)
    {
        var j = variant(Consumer(root, work, feed, "j", version, ""), bodies);
        var run = Build(j, cache, "-p:ApiLitePreCompile=true");
        Expect(failures, "J a peer generator adds a member, ApiLitePreCompile=true", run, true);
        var found = Diagnostics(run.Output);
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

        // What the runner prints is what it prints with no peer in the build. The oracle is one diagnostic the runner
        // really prints (a json.lite build property it refuses, JSONLITE008, which fails the build in both runs): the
        // lists must be the same and not empty, so a runner that prints nothing cannot pass.
        const string refused = "-p:JsonLiteNaming=nonsense";
        var peered = Build(variant(Consumer(root, work, feed, "j-runner", version, ""), bodies), cache,
            "-p:ApiLitePreCompile=true", refused);
        var plain = Consumer(root, work, feed, "j-runner-plain", version, "");
        File.WriteAllText(Path.Combine(plain, "PeerBodies.cs"), bodies);
        var unpeered = Build(plain, cache, "-p:ApiLitePreCompile=true", refused);
        List<Diag> Printed((int Exit, string Output) run) =>
            [.. Diagnostics(run.Output).Where(d => d.File == "ApiLiteRunner")];
        var withPeer = Printed(peered);
        var withoutPeer = Printed(unpeered);
        if (withoutPeer.Count == 0 || !withPeer.SequenceEqual(withoutPeer))
            failures.Add("CONSUMER_J_RUNNER the runner prints [" + string.Join("; ", withPeer.Select(d => d.Code))
                + "] with the peer in the build and [" + string.Join("; ", withoutPeer.Select(d => d.Code))
                + "] without it (at least one expected)");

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

        var runtimeOnly = variant(Consumer(root, work, feed, "j-runtimeonly", version, ""), bodies);
        AnalyzerProbe(runtimeOnly, withoutComposer: false);
        RuntimeOnlyClean(
            failures, "ApiLiteRuntimeOnly=true", runtimeOnly, Build(runtimeOnly, cache, "-p:ApiLiteRuntimeOnly=true"));

        // Reached through another project: the downstream project holds a type the peer extends and gets the package
        // from consumer A, so the package's analyzer is not among its analyzers.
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
        AnalyzerProbe(downstream, withoutComposer: false);
        RuntimeOnlyClean(failures, "a package reached through another project", downstream, Build(downstream, cache));
    }

    // The package's analyzer and generators are not in the build: the compiler's analyzer list lacks the package's
    // assembly, no APILITE031 and no analyzer failure (AD0001, CS8032, CS8034), no generated ApiLite file from the
    // compiler (gen/) or from the runner (obj/.../generated/), and the peer generator did run in it (its tree is
    // there), so the silence is not an empty build. The dir has been given AnalyzerProbe before its build.
    static void RuntimeOnlyClean(List<string> failures, string mode, string dir, (int Exit, string Output) run)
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

    // CONSUMER H (APIL-54), the peer contract for a MATERIALIZED peer: an MSBuild-only synthetic peer (a target of the
    // consumer that copies one source file into @(Compile)) completes a partial REST body with a [Required] property
    // and a partial [McpTool] body-shape class with the property and the longer constructor that binds it. The target
    // runs before the compiler (default mode) or before the ApiLitePreCompile target (pre-compile mode), so the
    // generators read the members as source. The build passes with warnings as errors and reports no APILITE031, and
    // the text the generators wrote carries the member in the validator, the OpenAPI schema, the JSON codec and the
    // MCP tool (in pre-compile mode: the text the runner wrote). The runtime half is MaterializedPeerRuntimeTests.
    static void Materialized(
        string root, string work, string feed, string cache, string version, List<string> failures)
    {
        var folder = Path.Combine(root, "tests", "PackConsumer");
        foreach (var preCompile in new[] { false, true })
        {
            var name = preCompile ? "h-precompile" : "h";
            var dir = Consumer(root, work, feed, name, version, "");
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

            // The failure line of one assertion: its own code in default mode, CONSUMER_H_PRECOMPILE in pre-compile
            // mode.
            string Code(string kind) => preCompile ? $"CONSUMER_H_PRECOMPILE ({kind})" : "CONSUMER_H_" + kind;
            var run = Build(dir, cache, preCompile
                ? ["-p:TreatWarningsAsErrors=true", "-p:ApiLitePreCompile=true"]
                : ["-p:TreatWarningsAsErrors=true"]);
            if (run.Exit != 0)
            {
                failures.Add($"{Code("BUILD")} the consumer with a materialized peer did not build with warnings as "
                    + $"errors (exit {run.Exit}):\n" + Tail(run.Output));
                continue;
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
            var validators = Text("ApiLite.Validators.g.cs");
            if (!validators.Contains("MaterializedRestBody", StringComparison.Ordinal)
                || !validators.Contains("Added is required", StringComparison.Ordinal))
                failures.Add($"{Code("VALIDATOR")} the validator text has no rule for MaterializedRestBody.Added");
            var schemas = Regex.Match(Text("ApiLite.OpenApi.g.cs"), @"Schemas = ""(?<s>(?:\\.|[^""\\])*)"";");
            if (!SchemaRequiresOnly(schemas.Groups["s"].Value, "MaterializedRestBody", "added"))
                failures.Add($"{Code("SCHEMA")} the Schemas of ApiLite.OpenApi.g.cs do not give MaterializedRestBody "
                    + "a property added and the required list [added], exactly");
            var codecs = Text("ApiLite.JsonCodecs.g.cs");
            if (!codecs.Contains("MaterializedRestBody", StringComparison.Ordinal)
                || Regex.Matches(codecs, @"\bAdded\b").Count < 2)
                failures.Add($"{Code("CODEC")} ApiLite.JsonCodecs.g.cs does not read and write "
                    + "MaterializedRestBody.Added");
            var tools = Text("ApiLite.McpTools.g.cs");
            if (!Regex.IsMatch(tools, @"new\(""materialized\.pick"", ""[^""]*"", new global::Neemle\.ApiLite"
                    + @"\.McpToolArgumentSpec\[\] \{[^}]*new\(""added"", ""string"", false, null, false, null\)"))
                failures.Add($"{Code("MCP")} the catalogue entry of materialized.pick does not list the argument "
                    + "added");
            var read = Regex.Match(
                tools, @"var (?<v>__k\d+) = global::Neemle\.ApiLite\.McpArgs\.Str\(__a, ""added""\);");
            if (!read.Success || !Regex.IsMatch(tools, @"\.Pick\(new global::PackConsumer\.Materialized"
                    + @"\.MaterializedToolShape\(__b\d+, " + read.Groups["v"].Value + @"\)\)"))
                failures.Add($"{Code("MCP")} the wrapper does not read the argument added and hand it to the "
                    + "shape's two-argument constructor");
        }
    }

    // CONSUMER K (APIL-50), APILITE030 and #pragma warning disable in both build modes. Two actions take a generic body
    // with a [Required] rule (no validator is generated for it, so each body parameter gets APILITE030); the second is
    // written between #pragma warning disable APILITE030 and restore, the first is its unsuppressed twin. Counted as
    // lines of the build output, distinct by text, per action:
    //   default mode: the compiler's pragma applies: Plain 1, Quiet 0 (CONSUMER_K_DEFAULT);
    //   ApiLitePreCompile=true: the runner prints what the generator driver reports and applies no #pragma, so it
    //   prints Plain 1, Quiet 1 (CONSUMER_K_PRECOMPILE, read at detailed verbosity because the package runs the runner
    //   with its standard output at low importance). MSBuild does not read those located lines as warnings: the build
    //   reports none (CONSUMER_K_PRECOMPILE_SURFACE). The Runner option filtering (APIL-58) is about the build
    //   properties the generators are given; it does not touch what the runner prints (Program.cs, run.Diagnostics).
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

    static void UncheckedPragma(
        string root, string work, string feed, string cache, string version, List<string> failures)
    {
        foreach (var preCompile in new[] { false, true })
        {
            var name = preCompile ? "k-precompile" : "k";
            var dir = Consumer(root, work, feed, name, version, "");
            File.WriteAllText(Path.Combine(dir, "UncheckedBodies.cs"), UncheckedBodies);
            // Detailed verbosity: the package runs the runner with its standard output at low importance, so a line
            // it prints that MSBuild does not read as a warning is shown only here.
            var run = Build(dir, cache, preCompile
                ? ["-v", "d", "-p:ApiLitePreCompile=true"]
                : ["-v", "d"]);
            var mode = preCompile ? "ApiLitePreCompile=true" : "default mode";
            if (run.Exit != 0)
            {
                failures.Add($"CONSUMER_K_BUILD {mode}: the consumer with two unchecked bodies did not build "
                    + $"(exit {run.Exit}):\n" + Tail(run.Output));
                continue;
            }
            var lines = new HashSet<string>(StringComparer.Ordinal);
            foreach (var text in run.Output.Split('\n'))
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
                    + $"expected {expected.Plain} and {expected.Quiet}:\n" + Tail(run.Output));
            else Console.WriteLine($"  consumer K {mode}: APILITE030 Plain {expected.Plain}, Quiet {expected.Quiet}");
            if (!preCompile) continue;
            // What the build itself reports: the runner's located lines are not MSBuild warnings, so none.
            var summary = Regex.Match(run.Output, @"^\s*(\d+) Warning\(s\)\s*$", RegexOptions.Multiline);
            if (!summary.Success || summary.Groups[1].Value != "0")
                failures.Add("CONSUMER_K_PRECOMPILE_SURFACE ApiLitePreCompile=true: the build reports "
                    + (summary.Success ? summary.Groups[1].Value : "no count of") + " warning(s), expected 0 "
                    + "(the runner's APILITE030 lines are not read as MSBuild warnings)");
        }
    }

    // The emitted Schemas constant is the members of a JSON object as a C# string literal: decoded, the schema of the
    // type has a property of exactly this name and a required list of exactly this name.
    static bool SchemaRequiresOnly(string literal, string type, string member)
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

    // Both types got the peer's tree: a clean build counts only when there was something to report.
    static void PeerRan(List<string> failures, string dir, string row)
    {
        var gen = Path.Combine(dir, "gen");
        var added = Directory.Exists(gen)
            ? Directory.GetFiles(gen, "Peer.*.g.cs", SearchOption.AllDirectories).Length
            : 0;
        if (added != 2)
            failures.Add($"CONSUMER_I_PEER {row}: the peer generator added {added} tree(s), expected 2");
    }

    static void Clean(List<string> failures, string code, string what, (int Exit, string Output) run)
    {
        var found = Diagnostics(run.Output);
        if (run.Exit != 0 || found.Count != 0)
            failures.Add($"{code} {what} did not leave the build clean "
                + $"(exit {run.Exit}, {found.Count} diagnostic(s)):\n" + Tail(run.Output));
        else Console.WriteLine($"  consumer I {what}: build clean");
    }

    // The distinct diagnostics a build printed (the compiler's closing summary repeats each one): with a source
    // location, or without one (a tool's own, such as CSC : warning AD0001 for an analyzer that threw).
    static List<Diag> Diagnostics(string output)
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

    // The analyzers the compiler is given, written after CoreCompile (so after every target that adds or removes one)
    // by a target of the consumer's own Directory.Build.targets; with withoutComposer, the Composer analyzer path the
    // package adds is taken out again just before the compiler runs.
    static void AnalyzerProbe(string dir, bool withoutComposer)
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
    static string[]? ScopedAnalyzers(string dir)
    {
        var file = Path.Combine(dir, "analyzers-scoped.txt");
        return File.Exists(file)
            ? File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0 && l != "probe").ToArray()
            : null;
    }

    static string[] ProbedAnalyzers(string dir)
    {
        var file = Path.Combine(dir, "analyzers.txt");
        return File.Exists(file)
            ? File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0 && l != "probe").ToArray()
            : [];
    }

    static IEnumerable<string> Generated(string dir)
    {
        var gen = Path.Combine(dir, "gen");
        return Directory.Exists(gen)
            ? Directory.GetFiles(gen, "*.g.cs", SearchOption.AllDirectories).Where(f => f.Replace('\\', '/').Contains("/Neemle.ApiLite.Generator/", StringComparison.Ordinal))
            : [];
    }

    // THE per-build deadline, defined once for every PackCheck leaf (APIL-46): a consumer build that has not ended
    // after this many seconds is killed with its process tree, and the run fails with CONSUMER_BUILD_DEADLINE and the
    // consumer's letter (the first segment of its directory name). It guards against a hang, not against slowness.
    // Basis (APIL-41 baseline, recorded on that item): the whole of packcheck-package took about 33 s warm for the
    // eight builds of the matrix (about 5 s a build); the slowest whole integration stage seen on this shared, loaded
    // host was 113 s (QA of APIL-41). 300 s for ONE build is 2.7 times that whole stage and 60 times a warm build.
    const int ConsumerBuildDeadlineSeconds = 300;
    const int DeadlineExit = -9999;

    // Thrown by Build when its deadline ends: the matrix stops there (a build that hangs says the host, the feed or the
    // compiler is stuck, and every later consumer would wait as long) and reports it as a failure of the run.
    sealed class ConsumerBuildDeadline(string message) : Exception(message);

    static (int Exit, string Output) Build(string dir, string cache, params string[] extra)
    {
        var run = Dotnet(
            dir,
            ["build", "-c", "Release", "-v", "q", "--nologo", "-p:UseSharedCompilation=false", "-nodeReuse:false",
                .. extra],
            TimeSpan.FromSeconds(ConsumerBuildDeadlineSeconds),
            ("NUGET_PACKAGES", cache));
        if (run.Exit != DeadlineExit) return run;
        var name = Path.GetFileName(dir);
        var letter = name.Split('-')[0].ToUpperInvariant();
        throw new ConsumerBuildDeadline($"CONSUMER_BUILD_DEADLINE {letter}: the build of consumer {name} did not end "
            + $"within {ConsumerBuildDeadlineSeconds} s and was killed:\n" + Tail(run.Output));
    }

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

    public static (int Exit, string Output) Dotnet(
        string dir, string[] arguments, params (string Key, string Value)[] environment) =>
        Dotnet(dir, arguments, null, environment);

    // With a deadline, a process (or an output pipe a child keeps open) still running at its end is killed with its
    // children; the answer is DeadlineExit and the output written so far.
    static (int Exit, string Output) Dotnet(
        string dir, string[] arguments, TimeSpan? deadline, params (string Key, string Value)[] environment)
    {
        var psi = new ProcessStartInfo("dotnet") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        foreach (var (key, value) in environment) psi.Environment[key] = value;
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        var output = new StringBuilder();
        var ended = new[] { new TaskCompletionSource(), new TaskCompletionSource() };
        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => Collect(output, ended[0], e);
        p.ErrorDataReceived += (_, e) => Collect(output, ended[1], e);
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        var limit = deadline ?? Timeout.InfiniteTimeSpan;
        var clock = Stopwatch.StartNew();
        var streams = new Task[] { ended[0].Task, ended[1].Task };
        if (p.WaitForExit(limit) && Task.WaitAll(streams, Remaining(limit, clock)))
            return (p.ExitCode, Written(output));
        if (!p.HasExited) p.Kill(entireProcessTree: true);
        Task.WaitAll(streams, TimeSpan.FromSeconds(10));
        return (DeadlineExit, Written(output));
    }

    static TimeSpan Remaining(TimeSpan limit, Stopwatch clock) =>
        limit == Timeout.InfiniteTimeSpan ? limit : TimeSpan.FromTicks(Math.Max(0, (limit - clock.Elapsed).Ticks));

    // A line of either stream joins the one output; the end of a stream (null data) is noted.
    static void Collect(StringBuilder output, TaskCompletionSource ended, DataReceivedEventArgs e)
    {
        if (e.Data is null) { ended.TrySetResult(); return; }
        lock (output) output.AppendLine(e.Data);
    }

    static string Written(StringBuilder output)
    {
        lock (output) return output.ToString();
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
