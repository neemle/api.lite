using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpResourceMetadataManualTests
{
    [Fact(DisplayName = "[UC-032] [APIL-139 AC16a] the manual's two option values give the resource and the metadata "
        + "URL it states")]
    public void The_example_values_give_the_stated_urls()
    {
        var block = Assert.Single(Regex.Matches(Manual(), @"```csharp\r?\n(?<code>[^`]*PublicBaseUrl[^`]*?)\r?\n```"));
        var code = block.Groups["code"].Value;

        var urls = McpResourceUrls.Of(new ApiLiteOptions
        {
            PublicBaseUrl = Assigned(code, "PublicBaseUrl"),
            McpPath = Assigned(code, "McpPath"),
        });

        Assert.Equal(2, code.Split('\n').Length);
        Assert.Contains("`" + urls.Resource + "`", Manual(), StringComparison.Ordinal);
        Assert.Contains("`" + urls.MetadataUrl + "`", Manual(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-032] [APIL-139 AC16a] a PublicBaseUrl that repeats McpPath publishes it twice, as the "
        + "manual says")]
    public void A_repeated_path_is_published_twice()
    {
        var urls = McpResourceUrls.Of(
            new ApiLiteOptions { PublicBaseUrl = "https://api.example/mcp", McpPath = "/mcp" });

        Assert.Equal("https://api.example/mcp/mcp", urls.Resource);
        Assert.Contains("`" + urls.Resource + "`", Manual(), StringComparison.Ordinal);
    }

    private static string Manual() => File.ReadAllText(LibraryTree.Path("docs", "installation-manual.md"));

    private static string Assigned(string code, string option) =>
        Regex.Match(code, @"options\." + option + " = \"(?<value>[^\"]*)\";").Groups["value"].Value;
}
