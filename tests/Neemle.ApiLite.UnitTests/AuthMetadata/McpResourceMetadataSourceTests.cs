using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpResourceMetadataSourceTests
{
    private const string UrlFile = "src/Neemle.ApiLite.Runtime/Auth/Metadata/Resource/McpResourceUrls.cs";

    [Fact(DisplayName = "[SEC][UC-032] [APIL-139 AC8] the well-known literal is written in McpResourceUrls.cs only")]
    public void One_well_known_literal()
    {
        var holding = Sources("src").Where(file => Read(file).Contains("oauth-protected-resource"));

        Assert.Equal([UrlFile], holding);
    }

    [Fact(DisplayName = "[UC-032] [APIL-139 AC8] the URLs are built at one place, once per mapping")]
    public void One_construction()
    {
        const string call = @"\bOf\(options\)|McpResourceUrls\.Of\(";

        var calls = Sources("src").SelectMany(file => Regex.Matches(Read(file), call).Select(_ => file));

        Assert.Equal([UrlFile], calls);
    }

    [Theory(DisplayName = "[APIL-139 AC12] the new files use none of the vocabulary the leaf forbids")]
    [InlineData("src/Neemle.ApiLite.Runtime/Auth/Metadata/Document")]
    [InlineData("tests/Neemle.ApiLite.UnitTests/AuthMetadata")]
    [InlineData("tests/Neemle.ApiLite.IntegrationTests/AuthMetadata")]
    public void No_forbidden_word(string folder)
    {
        var files = Sources(folder);
        string[] forbidden = ["ten" + "ant", "work" + "space"];

        Assert.NotEmpty(files);
        Assert.DoesNotContain(
            files, file => forbidden.Any(word => Read(file).Contains(word, StringComparison.OrdinalIgnoreCase)));
    }

    private static string Read(string file) => File.ReadAllText(LibraryTree.Path(file.Split('/')));

    private static string[] Sources(string folder) =>
        [.. Directory.EnumerateFiles(Path.Combine(LibraryTree.Root, folder), "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(LibraryTree.Root, file).Replace('\\', '/'))
            .Where(file => !file.Contains("/bin/") && !file.Contains("/obj/"))
            .Order(StringComparer.Ordinal)];
}
