using GuardPlant = (string Name, string Path, string Text, string[] Allowed, string? Expect);

namespace CoverageGate;

// The self-test of the exclusion guard: one file per plant, written into a tree of its own, judged by the same Check
// the stage runs. Expect is the one finding the guard must report, or null when the tree must be accepted.
internal static class GuardSelfTest
{
    private const string Settings = "tests/coverage.runsettings";

    internal static GuardPlant[] Cases() =>
        [.. SourceCases(), .. SettingsCases(), .. GuardTreeCases.All(), .. GuardAttributeCases.All()];

    // The plants judged: one file each, and the symlink plants.
    internal static int Planted => Cases().Length + GuardLinkCases.All().Length;

    private static GuardPlant[] SourceCases() =>
    [
        ("clean source", "src/A.cs", "class A { }", [], null),
        ("ExcludeFromCodeCoverage", "src/A.cs", "[ExcludeFromCodeCoverage] class A { }", [],
            "src/A.cs: ExcludeFromCodeCoverage"),
        ("the attribute on the assembly, spelled with Attribute", "src/A.cs",
            "[assembly: System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute]", [],
            "src/A.cs: ExcludeFromCodeCoverage"),
        ("ExcludeFromCoverage", "src/A.cs", "[ExcludeFromCoverage] class A { }", [], "src/A.cs: ExcludeFromCoverage"),
        ("GeneratedCode", "src/A.cs", "[GeneratedCode(\"t\", \"1\")] class A { }", [], "src/A.cs: GeneratedCode"),
        ("CompilerGenerated", "src/A.cs", "[CompilerGenerated] class A { }", [], "src/A.cs: CompilerGenerated"),
        ("CompilerGenerated, as a verbatim identifier", "src/A.cs", "[@CompilerGenerated] class A { }", [],
            "src/A.cs: CompilerGenerated"),
        ("Obsolete is no exclusion: coverlet keeps it in the report", "src/A.cs", "[Obsolete] class A { }", [], null),
        ("a name in a comment is a finding: the scan is plain text", "src/A.cs",
            "// [ExcludeFromCodeCoverage]\nclass A { }", [], "src/A.cs: ExcludeFromCodeCoverage"),
        ("a longer identifier is another word", "src/A.cs", "class A { GeneratedCodeAnalysisFlags f; }", [], null),
        ("an attribute under obj is build output, not source", "src/P/obj/G.cs",
            "[GeneratedCode(\"t\", \"1\")] class G { }", [], null),
        ("a waiver on the allow-list", "src/A.cs", "[GeneratedCode] class A { }", ["src/A.cs: GeneratedCode"],
            null),
        ("a waiver for another file", "src/B.cs", "[GeneratedCode] class B { }", ["src/A.cs: GeneratedCode"],
            "src/B.cs: GeneratedCode"),
    ];

    private static GuardPlant[] SettingsCases() =>
    [
        ("an Exclude of the runsettings", Settings, "<RunSettings><Exclude>[*]X*</Exclude></RunSettings>", [],
            $"{Settings}: Exclude"),
        ("an ExcludeByFile of a project", "src/P/P.csproj",
            "<Project><PropertyGroup><ExcludeByFile>a.cs</ExcludeByFile></PropertyGroup></Project>", [],
            "src/P/P.csproj: ExcludeByFile"),
        ("an ExcludeByAttribute of a props file", "Directory.Build.props",
            "<Project><ItemGroup><ExcludeByAttribute>X</ExcludeByAttribute></ItemGroup></Project>", [],
            "Directory.Build.props: ExcludeByAttribute"),
        ("settings that include and exclude no code", Settings, "<RunSettings><Include>[A]*</Include>"
            + "<ExcludeAssembliesWithoutSources>None</ExcludeAssembliesWithoutSources></RunSettings>", [], null),
        ("a settings file that is not XML", Settings, "<RunSettings>", [], $"{Settings}: not readable as XML"),
    ];

    internal static List<string> Run()
    {
        var bad = new List<string>();
        foreach (var plant in Cases())
        {
            var root = Directory.CreateTempSubdirectory("coverage-guard-").FullName;
            try { bad.AddRange(One(root, plant)); }
            finally { Directory.Delete(root, true); }
        }
        bad.AddRange(GuardLinkCases.Run());
        return bad;
    }

    private static List<string> One(string root, GuardPlant plant)
    {
        var file = Path.Combine(root, plant.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, plant.Text);
        return Verdict(plant.Name, ExclusionGuard.Check(root, plant.Allowed), plant.Expect);
    }

    // No failure when the guard found exactly the expected finding (or nothing, when Expect is null).
    internal static List<string> Verdict(string name, List<string> found, string? expect)
    {
        string[] expected = expect is null ? [] : [expect];
        return found.SequenceEqual(expected) ? []
            : [$"{name}: the guard found [{string.Join("; ", found)}], expected [{string.Join("; ", expected)}]"];
    }
}
