using GuardPlant = (string Name, string Path, string Text, string[] Allowed, string? Expect);

namespace CoverageGate;

// The self-test of the exclusion guard: one file per plant, written into a tree of its own, judged by the same Check
// the stage runs. Expect is the one finding the guard must report, or null when the tree must be accepted.
internal static class GuardSelfTest
{
    private const string Settings = "tests/coverage.runsettings";

    internal static GuardPlant[] Cases() => [.. SourceCases(), .. SettingsCases()];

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
        ("Obsolete, as a verbatim identifier", "src/A.cs", "[@Obsolete] class A { }", [], "src/A.cs: Obsolete"),
        ("the names in a comment, a string and a longer identifier", "src/A.cs",
            "// [ExcludeFromCodeCoverage]\nclass A { string s = \"[Obsolete]\"; GeneratedCodeAnalysisFlags f; }", [],
            null),
        ("an attribute under obj is build output, not source", "src/P/obj/G.cs",
            "[GeneratedCode(\"t\", \"1\")] class G { }", [], null),
        ("a waiver on the allow-list", "src/A.cs", "[Obsolete] class A { }", ["src/A.cs: Obsolete"], null),
        ("a waiver for another file", "src/B.cs", "[Obsolete] class B { }", ["src/A.cs: Obsolete"],
            "src/B.cs: Obsolete"),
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
        return bad;
    }

    private static List<string> One(string root, GuardPlant plant)
    {
        var file = Path.Combine(root, plant.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, plant.Text);
        var found = ExclusionGuard.Check(root, plant.Allowed);
        string[] expected = plant.Expect is null ? [] : [plant.Expect];
        return found.SequenceEqual(expected) ? []
            : [$"{plant.Name}: the guard found [{string.Join("; ", found)}], expected [{string.Join("; ", expected)}]"];
    }
}
