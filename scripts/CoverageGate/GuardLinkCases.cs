using LinkPlant = (string Name, string[] Allowed, string? Expect);

namespace CoverageGate;

// The symlink plants of the exclusion guard, each in a tree of its own: a folder of src that is a link to a folder
// holding an excluded class. The guard does not follow the link, so it names the link and nothing else.
internal static class GuardLinkCases
{
    private const string Link = "src/Neemle.ApiLite.Runner";

    internal static LinkPlant[] All() =>
    [
        ("a symlinked folder under src", [], $"{Link}: symlink not followed"),
        ("a symlink on the allow-list", [$"{Link}: symlink not followed"], null),
    ];

    internal static List<string> Run()
    {
        var bad = new List<string>();
        foreach (var plant in All()) bad.AddRange(One(plant));
        return bad;
    }

    private static List<string> One(LinkPlant plant)
    {
        var root = Directory.CreateTempSubdirectory("coverage-guard-").FullName;
        try
        {
            var target = Directory.CreateDirectory(Path.Combine(root, "elsewhere")).FullName;
            File.WriteAllText(Path.Combine(target, "X.cs"), "[ExcludeFromCodeCoverage] class X { }");
            var link = Path.Combine(root, Link);
            Directory.CreateDirectory(Path.GetDirectoryName(link)!);
            Directory.CreateSymbolicLink(link, target);
            return GuardSelfTest.Verdict(plant.Name, ExclusionGuard.Check(root, plant.Allowed), plant.Expect);
        }
        finally { Directory.Delete(root, true); }
    }
}
