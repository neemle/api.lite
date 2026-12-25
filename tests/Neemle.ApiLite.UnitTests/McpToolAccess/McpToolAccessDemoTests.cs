using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpToolAccessDemoTests
{
    private const string BeforeHash = "00c9a865573778d03f64c507cdac93fde4e229f2203066203d8f367e7da2e827";

    private const string Dictionary = "<\n        string,\n        global::Neemle.ApiLite.McpGeneratedToolAccess>";

    private const string Map = "global::System.Collections.Generic.IReadOnlyDictionary";

    private const string FieldStart = "    private static readonly " + Map + Dictionary + " ApiLiteToolAccess";

    private const string PropertyStart = "\n    protected override " + Map + Dictionary + " ToolAccess";

    private static string Cut(string text, string start, string end)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, "the generated host holds no " + start.Trim());
        var to = text.IndexOf(end, from, StringComparison.Ordinal) + end.Length;
        return text.Remove(from, to - from);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-174] the demo's generated MCP registration differs from the one before "
        + "APIL-174 only by the table field and the ToolAccess override: without those lines its SHA-256 is the "
        + "old golden")]
    public void The_demo_differs_by_the_two_added_members_only()
    {
        var text = DemoBuild.Demo.Generated["ApiLite.McpRegistration.g.cs"];

        var without = Cut(Cut(text, FieldStart, "    };\n"), PropertyStart, ";\n");

        var actual = DemoBuild.Hash(without);
        Assert.True(
            string.Equals(BeforeHash, actual, StringComparison.Ordinal),
            "GOLDEN McpRegistration-without-the-table " + actual);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-174] every tool of the demo host is a public row of its table")]
    public void The_demo_tools_are_public_rows()
    {
        var provider = new ServiceCollection().BuildServiceProvider();
        var table = McpToolAccessProbe.Table(DemoBuild.Demo.Registration.Create(provider));

        Assert.Equal(["caller.token", "fields.list", "items.create", "items.get", "items.inspect", "items.list"],
            table.Keys.Order(StringComparer.Ordinal));
        Assert.All(table.Values, row => Assert.Equal(default(McpGeneratedToolAccess), row));
    }
}
