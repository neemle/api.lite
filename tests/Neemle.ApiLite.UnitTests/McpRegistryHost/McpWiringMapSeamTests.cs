using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpWiringMapSeamTests
{
    private const string Initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize"}""";

    [Fact(DisplayName = "[APIL-79] two hosts mapped through the seam in one process each answer initialize with their "
                        + "own options and hold their own registry")]
    public async Task Two_hosts_are_independent()
    {
        await using var first = await McpWiringRig.StartAsync(configure: o => o.McpServerName = "first");
        await using var second = await McpWiringRig.StartAsync(configure: o =>
        {
            o.McpServerName = "second";
            o.McpPath = "/rpc";
        });

        first.Registry.Add(McpWiringProbe.Runtime("only_first"));

        Assert.Contains("\"serverInfo\":{\"name\":\"first\"", await first.PostAsync(Initialize));
        Assert.Contains("\"serverInfo\":{\"name\":\"second\"", await second.PostAsync(Initialize));
        Assert.Contains("only_first", await first.ListedAsync());
        Assert.Equal(McpWiringProbe.GeneratedNames, await second.ListedAsync());
    }

    [Fact(DisplayName = "[APIL-79] MapApiLite calls the seam once and maps the MCP path nowhere else")]
    public void MapApiLite_has_one_call_of_the_seam()
    {
        var extensions = File.ReadAllText(
            LibraryTree.Path("src", "Neemle.ApiLite.Runtime", "ApiLiteExtensions.cs"));

        Assert.Equal(1, Count(extensions, @"\bMcpEndpoint\s*\.\s*Map\s*\("));
        Assert.Equal(0, Count(extensions, @"\bMcpPath\b"));
        Assert.Equal(0, Count(extensions, @"\bMapPost\b"));
        Assert.Equal(0, Count(extensions, @"\bAnswerMcp\b"));
    }

    private static int Count(string text, string pattern) =>
        Regex.Matches(text, pattern, RegexOptions.None, TimeSpan.FromSeconds(10)).Count;
}
