using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpGeneratedToolAccessMappingTests
{
    public static TheoryData<bool, string?, bool, McpAccessKind, string?> Rows => new()
    {
        { false, null, false, McpAccessKind.Public, null },
        { false, null, true, McpAccessKind.Public, null },
        { true, null, false, McpAccessKind.Authenticated, null },
        { true, null, true, McpAccessKind.Authenticated, null },
        { true, "p", false, McpAccessKind.Permission, "p" },
        { true, "p", true, McpAccessKind.Permission, "p" },
        { false, "p", false, McpAccessKind.Permission, "p" },
        { false, "p", true, McpAccessKind.Permission, "p" },
        { true, "", false, McpAccessKind.Permission, "" },
    };

    [Theory(DisplayName = "[SEC][UC-042][APIL-174] the internal Access of a generated row is Public without a "
        + "permission or authentication, Authenticated with authentication only, and Permission for any row that "
        + "names a permission (a row that names one without Authorize reads as Permission: fail closed); "
        + "ResourceBound never changes it")]
    [MemberData(nameof(Rows))]
    public void The_mapping_follows_the_table(
        bool authorize, string? permission, bool resourceBound, McpAccessKind kind, string? name)
    {
        var access = new McpGeneratedToolAccess(authorize, permission, resourceBound).Access;

        Assert.Equal(new McpToolAccess(kind, name), access);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-174] the runtime assembly holds exactly one type named McpToolAccess, the "
        + "APIL-78 one, and the descriptor is the separate McpGeneratedToolAccess")]
    public void One_type_is_named_McpToolAccess()
    {
        var named = typeof(McpHost).Assembly.GetTypes().Where(t => t.Name == "McpToolAccess").ToArray();

        Assert.Equal([typeof(McpToolAccess)], named);
        Assert.Equal(typeof(McpHost).Assembly, typeof(McpGeneratedToolAccess).Assembly);
        Assert.Equal("Neemle.ApiLite", typeof(McpGeneratedToolAccess).Namespace);
        Assert.NotEqual(typeof(McpToolAccess), typeof(McpGeneratedToolAccess));
    }
}
