using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PackCheck;

internal static class DemoGuard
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
        var cases = PlantedBypasses();
        foreach (var (name, project, extra, expected) in cases)
            bad.AddRange(Planted(name, project, extra, expected));
        bad.AddRange(CleanDemo());
        foreach (var b in bad) Console.WriteLine("FAIL " + b);
        Console.WriteLine(bad.Count == 0 ? $"PASS demo guard self-test: {cases.Length} planted bypasses refused, a clean demo accepted" : $"FAIL demo guard self-test: {bad.Count}");
        return bad.Count == 0 ? 0 : 1;
    }

    static (string Name, string Project, string? Extra, string Expected)[] PlantedBypasses() =>
    [
        ("a project reference", "<Project><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /><ProjectReference Include=\"x.csproj\" /></ItemGroup></Project>", null, "DEMO_PROJECT_REFERENCE"),
        ("a second package", "<Project><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /><PackageReference Include=\"Other\" /></ItemGroup></Project>", null, "DEMO_PACKAGE"),
        ("no package", "<Project><ItemGroup /></Project>", null, "DEMO_PACKAGE"),
        ("an assembly reference", "<Project><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /><Reference Include=\"x.dll\" /></ItemGroup></Project>", null, "DEMO_ASSEMBLY_REFERENCE"),
        ("a shell script", "<Project><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /></ItemGroup></Project>", "run.sh", "DEMO_SHELL"),
        ("a path out of the repository", "<Project><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /><Compile Include=\"../../x.cs\" /></ItemGroup></Project>", null, "DEMO_ESCAPE"),
        ("library sources compiled in", "<Project><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /><Compile Include=\"src/x.cs\" /></ItemGroup></Project>", null, "DEMO_SOURCE_INCLUDE"),
        ("a binding property", "<Project><PropertyGroup><ApiLiteApiHelpers>X.Http</ApiLiteApiHelpers></PropertyGroup><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /></ItemGroup></Project>", null, "DEMO_BINDING_PROPERTY"),
    ];

    // One planted bypass in a throwaway demo folder: the guard must report the code it is planted for.
    static List<string> Planted(string name, string project, string? extra, string expected)
    {
        var bad = new List<string>();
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
        return bad;
    }

    // A demo that consumes the package and nothing else is accepted.
    static List<string> CleanDemo()
    {
        var bad = new List<string>();
        var clean = Path.Combine(Path.GetTempPath(), "apilite-demoguard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(clean);
        try
        {
            File.WriteAllText(Path.Combine(clean, "Demo.csproj"), "<Project><ItemGroup><PackageReference Include=\"Neemle.ApiLite\" /></ItemGroup></Project>");
            if (Check(clean).Count != 0) bad.Add("a clean demo was refused");
        }
        finally { Directory.Delete(clean, true); }
        return bad;
    }
}
