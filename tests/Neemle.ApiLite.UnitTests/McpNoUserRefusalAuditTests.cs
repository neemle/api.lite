using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-137: a caller with no GUID user id is refused a tool that needs a user with none of the application's checks
// asked, so the fact is handed to the [assembly: ApiLiteDenialAudit] method.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpNoUserRefusalAuditTests
{
    private static PermissionDenialAudit Record(string tool) =>
        new(Guid.Empty, Guid.Empty, null, "mcp.tool", Guid.Empty, tool);

    [Theory(DisplayName = "[SEC][UC-041] [APIL-137] a tool that needs a user, called by a caller with no GUID user id, "
        + "is handed to the declared denial audit: no actor, no entity, the tool's name")]
    [InlineData("mixed.auth", null, "Unauthorized")]
    [InlineData("mixed.perm", null, "Unauthorized")]
    [InlineData("mixed.current", null, "Unauthorized")]
    [InlineData("mixed.auth", "service-account", CurrentUserRefusal.Text)]
    public void A_no_user_refusal_is_handed_over(string tool, string? caller, string text)
    {
        McpSecurityFixtures.Reset();

        var answer = McpSecurityHarness.CallOn(McpSecurityHarness.DeclaredFixture, tool, "{}", caller);

        Assert.Equal((true, text), (answer.IsError, answer.Text));
        Assert.Equal(Record(tool), Assert.Single(McpSecurityFixtures.Denials));
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[UC-041] [APIL-137] a served call, of a private tool by a user or of a public one by nobody, "
        + "hands nothing to the denial audit")]
    public void A_served_call_hands_nothing()
    {
        McpSecurityFixtures.Reset();

        var own = McpSecurityHarness.CallOn(McpSecurityHarness.DeclaredFixture, "mixed.auth", "{}", McpGateRig.User);
        var open = McpSecurityHarness.CallOn(McpSecurityHarness.DeclaredFixture, "mixed.public", "{}", null);

        Assert.False(own.IsError, own.Wire);
        Assert.False(open.IsError, open.Wire);
        Assert.Empty(McpSecurityFixtures.Denials);
    }

    [Fact(DisplayName = "[SEC][UC-047] [APIL-137] a tool added at run time that needs a user hands its refusal of a "
        + "caller with none to the denial audit")]
    public void A_runtime_tools_refusal_is_handed_over()
    {
        var rig = new McpGateRig();
        rig.Registry.Add(McpGateRig.Entry("rt.signed", McpToolAccess.Authenticated));

        var answer = rig.Call("rt.signed", null);

        Assert.Equal((true, "Unauthorized"), (answer.IsError, answer.Text));
        Assert.Equal(Record("rt.signed"), Assert.Single(McpSecurityFixtures.Denials));
    }
}
