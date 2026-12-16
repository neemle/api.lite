using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed partial class McpVisibilitySingleRuleTests
{
    private const string Visibility = "McpVisibility.cs";
    private const string Gate = "McpRegistryGate.cs";
    private const string Visible = "McpVisibleTools.cs";

    private static string RuntimeRoot =>
        Path.GetDirectoryName(LibraryTree.Path("src", "Neemle.ApiLite.Runtime", "Neemle.ApiLite.Runtime.csproj"))!;

    private static Dictionary<string, string> Sources() =>
        Directory.GetFiles(RuntimeRoot, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .ToDictionary(file => file, File.ReadAllText);

    [GeneratedRegex(@"\bAllows\(\s*McpToolAccess\b")]
    private static partial Regex PredicateDefinition();

    [GeneratedRegex(@"\bListed\(\s*McpToolAccess\b")]
    private static partial Regex ListDefinition();

    [GeneratedRegex(@"McpVisibility\.Allows\(")]
    private static partial Regex QualifiedAllows();

    [GeneratedRegex(@"await Allows\(")]
    private static partial Regex InnerAllows();

    private static string[] Where(Dictionary<string, string> sources, Regex token) =>
        [.. sources.Where(x => token.IsMatch(x.Value)).Select(x => Path.GetFileName(x.Key)).Order()];

    private static int Total(Dictionary<string, string> sources, Regex token) =>
        sources.Values.Sum(text => token.Count(text));

    [Fact(DisplayName = "[SEC][UC-042][APIL-104 AC2a] the runtime holds ONE definition of McpVisibility.Allows over "
                        + "McpToolAccess and exactly two call sites of it: inside Listed and in the registry gate")]
    public void Allows_is_defined_once_and_called_twice()
    {
        var sources = Sources();

        Assert.Equal([Visibility], Where(sources, PredicateDefinition()));
        Assert.Equal(1, Total(sources, PredicateDefinition()));
        Assert.Equal([Gate], Where(sources, QualifiedAllows()));
        Assert.Equal(1, Total(sources, QualifiedAllows()));
        Assert.Equal([Visibility], Where(sources, InnerAllows()));
        Assert.Equal(1, Total(sources, InnerAllows()));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-104 AC2a] McpVisibility.Listed is defined once, over McpToolAccess, and "
                        + "the code that builds the list calls it; the list never calls Allows")]
    public void Listed_is_defined_once_and_the_lists_only_entry()
    {
        var sources = Sources();

        Assert.Equal([Visibility], Where(sources, ListDefinition()));
        Assert.Equal(1, Total(sources, ListDefinition()));
        Assert.Contains(Visible, Where(sources, new Regex(@"McpVisibility\.Listed\(")));
        Assert.DoesNotContain(Visible, Where(sources, new Regex(@"\bAllows\(")));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-104 AC2a] only the visibility class reads a caller's user id as a Guid: "
                        + "the list and the call routine share UserOf")]
    public void One_reader_of_the_user_id()
    {
        var sources = Sources();

        Assert.Equal([Visibility], Where(sources, new Regex(@"Guid\.TryParse\(\s*caller\.UserId")));
    }
}
