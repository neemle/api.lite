using GuardPlant = (string Name, string Path, string Text, string[] Allowed, string? Expect);

namespace CoverageGate;

// The plants of the tree rules of the exclusion guard: a project of src that compiles source and is not one of the
// shipped assemblies (nothing ships ungated), and which folders the walk skips. The three shipped names are written
// out here and not read from Gate.Shipped, so a list cut short in the gate shows.
internal static class GuardTreeCases
{
    private const string Code = "class X { }";
    private const string Excluded = "[ExcludeFromCodeCoverage] class X { }";
    private const string ExcludeFile =
        "<Project><PropertyGroup><ExcludeByFile>a</ExcludeByFile></PropertyGroup></Project>";
    private const string Ungated = "compiles source, not gated";
    private const string Runner = "src/Neemle.ApiLite.Runner";

    internal static GuardPlant[] All() => [.. Projects(), .. Folders()];

    private static GuardPlant[] Projects() =>
    [
        ("the package project compiles a source file", "src/Neemle.ApiLite/X.cs", Code, [],
            $"src/Neemle.ApiLite: {Ungated}"),
        ("a fourth project compiles a source file", "src/Neemle.ApiLite.Fourth/X.cs", Code, [],
            $"src/Neemle.ApiLite.Fourth: {Ungated}"),
        ("a fourth project, the file in a subfolder", "src/Neemle.ApiLite.Fourth/Sub/X.cs", Code, [],
            $"src/Neemle.ApiLite.Fourth: {Ungated}"),
        ("the Generator is shipped", "src/Neemle.ApiLite.Generator/X.cs", Code, [], null),
        ("the Runtime is shipped", "src/Neemle.ApiLite.Runtime/X.cs", Code, [], null),
        ("the Runner is shipped", $"{Runner}/X.cs", Code, [], null),
        ("a waiver for a fourth project", "src/Neemle.ApiLite.Fourth/X.cs", Code,
            [$"src/Neemle.ApiLite.Fourth: {Ungated}"], null),
    ];

    private static GuardPlant[] Folders() =>
    [
        ("artifacts below a project is walked", $"{Runner}/artifacts/X.cs", Excluded, [],
            $"{Runner}/artifacts/X.cs: ExcludeFromCodeCoverage"),
        ("artifacts at the repository root is skipped", "artifacts/P.csproj", ExcludeFile, [], null),
        (".dev-temp at the repository root is skipped", ".dev-temp/P.props", ExcludeFile, [], null),
        (".dev-data below a project is walked", $"{Runner}/.dev-data/X.cs", Excluded, [],
            $"{Runner}/.dev-data/X.cs: ExcludeFromCodeCoverage"),
        ("bin below a project is build output", $"{Runner}/bin/X.cs", Excluded, [], null),
    ];
}
