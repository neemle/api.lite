using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed partial class McpVisibilityCallSitesTests
{
    private const string Visibility = "McpVisibility.cs";
    private const string Gate = "McpRegistryGate.cs";
    private const string Visible = "McpVisibleTools.cs";
    private const string EventVisibility = "McpEventVisibility.cs";

    private static string RuntimeRoot =>
        Path.GetDirectoryName(LibraryTree.Path("src", "Neemle.ApiLite.Runtime", "Neemle.ApiLite.Runtime.csproj"))!;

    private static Dictionary<string, string> Sources() =>
        Directory.GetFiles(RuntimeRoot, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .ToDictionary(file => file, File.ReadAllText);

    [GeneratedRegex(@"\bAllows\(\s*McpToolAccess\b")]
    private static partial Regex AllowsDefinition();

    [GeneratedRegex(@"\bListed\(\s*McpToolAccess\b")]
    private static partial Regex ListedDefinition();

    [GeneratedRegex(@"McpVisibility\.Listed\(")]
    private static partial Regex ListedCall();

    [GeneratedRegex(@"McpVisibility\.Allows\(|await Allows\(")]
    private static partial Regex AllowsCall();

    private static string[] Where(Dictionary<string, string> sources, Regex token) =>
        [.. sources.Where(x => token.IsMatch(x.Value)).Select(x => Path.GetFileName(x.Key)).Order()];

    private static int Total(Dictionary<string, string> sources, Regex token) =>
        sources.Values.Sum(text => token.Count(text));

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC2] there is no second definition of Allows or Listed, exactly three "
                        + "call sites of Listed (the generated list and the registry list in McpVisibleTools, the "
                        + "event type list in McpEventVisibility) and still exactly two call sites of Allows (inside "
                        + "Listed and the registry call gate)")]
    public void The_predicate_has_one_definition_and_the_known_call_sites()
    {
        var sources = Sources();

        Assert.Equal([Visibility], Where(sources, AllowsDefinition()));
        Assert.Equal(1, Total(sources, AllowsDefinition()));
        Assert.Equal([Visibility], Where(sources, ListedDefinition()));
        Assert.Equal(1, Total(sources, ListedDefinition()));
        Assert.Equal([EventVisibility, Visible], Where(sources, ListedCall()));
        Assert.Equal(3, Total(sources, ListedCall()));
        Assert.Equal(2, Total(sources, AllowsCall()));
        Assert.Equal([Gate, Visibility], Where(sources, AllowsCall()));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC2] the registry entries are listed through Listed with the access "
                        + "they declare and 'has a host gate', the generated rows with their access and their "
                        + "resource-bound flag")]
    public void The_registry_list_feeds_listed_the_declared_access_and_the_gate()
    {
        var text = Sources().Single(x => Path.GetFileName(x.Key) == Visible).Value;

        Assert.Contains(
            "McpVisibility.Listed(security.Access, security.Gate is not null,", text, StringComparison.Ordinal);
        Assert.Contains("McpVisibility.Listed(row.Access, row.ResourceBound,", text, StringComparison.Ordinal);
    }
}
