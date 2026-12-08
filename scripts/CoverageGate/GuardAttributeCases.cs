using GuardPlant = (string Name, string Path, string Text, string[] Allowed, string? Expect);

namespace CoverageGate;

// The plants of the attribute rule of the exclusion guard: an Include or Update attribute of a project, props or
// targets file that names one of the guarded attributes puts it on the assembly or under an alias without a source
// line (AssemblyAttribute, Using Alias).
internal static class GuardAttributeCases
{
    private const string Project = "src/P/P.csproj";
    private const string Qualified = "System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage";

    internal static GuardPlant[] All() =>
    [
        ("AssemblyAttribute of the attribute", Project, Wrap($"<AssemblyAttribute Include=\"{Qualified}\" />"), [],
            $"{Project}: Include names ExcludeFromCodeCoverage"),
        ("Using with an Alias, spelled with Attribute", Project,
            Wrap($"<Using Include=\"{Qualified}Attribute\" Alias=\"X\" />"), [],
            $"{Project}: Include names ExcludeFromCodeCoverage"),
        ("an Update of a targets file", "Directory.Build.targets",
            Wrap("<AssemblyAttribute Update=\"System.CodeDom.Compiler.GeneratedCode\" />"), [],
            "Directory.Build.targets: Update names GeneratedCode"),
        ("the name written as a character reference", Project,
            Wrap("<AssemblyAttribute Include=\"&#69;xcludeFromCoverage\" />"), [],
            $"{Project}: Include names ExcludeFromCoverage"),
        ("a package reference", Project,
            Wrap("<PackageReference Include=\"coverlet.collector\" Version=\"10.1.1\" PrivateAssets=\"all\" />"), [],
            null),
        ("a file whose name only begins with a guarded name", Project,
            Wrap("<Compile Include=\"GeneratedCodeAnalysisFlags.cs\" />"), [], null),
        ("Obsolete as an assembly attribute is no exclusion", Project,
            Wrap("<AssemblyAttribute Include=\"System.ObsoleteAttribute\" />"), [], null),
        ("a waiver on the allow-list", Project, Wrap($"<AssemblyAttribute Include=\"{Qualified}\" />"),
            [$"{Project}: Include names ExcludeFromCodeCoverage"], null),
    ];

    private static string Wrap(string item) => $"<Project><ItemGroup>{item}</ItemGroup></Project>";
}
