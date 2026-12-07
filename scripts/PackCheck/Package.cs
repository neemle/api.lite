using System.IO.Compression;
using System.Xml.Linq;

namespace PackCheck;

internal static class Package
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
        var pins = Pins.Read(root, version);
        var (_, composer, roslyn, jsonLite) = pins;

        Verify(root, nupkg, pins, RestoreCache.Folder(), failures);
        if (failures.Count == 0) SourceWiring.SelfTest(root, nupkg, pins, failures);
        if (failures.Count == 0) Matrix.Run(root, nupkg, version, composer, roslyn, jsonLite, failures);

        foreach (var f in failures) Console.WriteLine("FAIL " + f);
        Console.WriteLine(failures.Count == 0
            ? $"PASS {Path.GetFileName(nupkg)}: one package, family assemblies only, Neemle.CSharpComposer {composer}, Microsoft.CodeAnalysis.CSharp {roslyn} and Neemle.JsonLite {jsonLite} (same Composer) declared and not embedded, consumer matrix green"
            : $"FAIL {failures.Count} check(s)");
        return failures.Count == 0 ? 0 : 1;
    }

    // Every check of the package and of the two source records that needs no consumer build; the numbers are the
    // planted records each record's self-test refused (SourceWiring reads them: 0 means the self-test did not run).
    internal static (int JsonLite, int Composer) Verify(
        string root, string nupkg, Pins pins, string cache, List<string> failures)
    {
        CheckEntries(nupkg, failures);
        GeneratorDll.CheckPacked(nupkg, failures);
        CheckNuspec(nupkg, pins.Version, pins.Composer, pins.Roslyn, pins.JsonLite, failures);
        var jsonLite = JsonLite.Check(root, pins.JsonLite, pins.Composer, failures, cache);
        var composer = ComposerRecord.Check(root, pins.Composer, cache, failures);
        return (jsonLite, composer);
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
