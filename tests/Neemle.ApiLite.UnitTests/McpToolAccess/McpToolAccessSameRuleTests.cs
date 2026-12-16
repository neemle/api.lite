using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpToolAccessSameRuleTests
{
    private static string Source(string file) =>
        File.ReadAllText(LibraryTree.Path("src", "Neemle.ApiLite.Generator", file));

    private static int Count(string text, string token) =>
        text.Split(token, StringSplitOptions.None).Length - 1;

    [Fact(DisplayName = "[SEC][UC-042][APIL-174] the descriptor rows are built from the one ActionSecurity.Security "
        + "of each tool: ActionSecurity.Of is called once per tool in the registration generator, feeds "
        + "RequiresAuthentication, the requirements and the table, and neither table file holds a second copy of "
        + "the rule")]
    public void The_table_is_built_from_the_one_rule()
    {
        var registration = Source("RegistrationGenerator.cs");
        var emit = Source("McpToolEmit.cs");
        var security = Source("McpToolGenerator.Security.cs");

        Assert.Equal(1, Count(registration, "ActionSecurity.Of("));
        Assert.Equal(1, Count(Source("McpToolGenerator.cs"), "ActionSecurity.Of("));
        Assert.Contains("AuthenticatedTools(tools)", registration, StringComparison.Ordinal);
        Assert.Contains("McpRequirements(tools, b, declarations)", registration, StringComparison.Ordinal);
        Assert.Contains("ToolAccess(tools)", registration, StringComparison.Ordinal);
        Assert.Contains(
            "AccessRow(string tool, IMethodSymbol action, ActionSecurity.Security security)", security,
            StringComparison.Ordinal);
        foreach (var text in new[] { emit, security })
        {
            Assert.Equal(0, Count(text, "ActionSecurity.Of("));
            Assert.Equal(0, Count(text, "ActionSecurity.AuthorizeAttribute"));
            Assert.Equal(0, Count(text, "ActionSecurity.PermissionAttribute"));
            Assert.Equal(0, Count(text, "ActionSecurity.CurrentUserAttribute"));
            Assert.Equal(0, Count(text, "HasAttr("));
        }
    }
}
