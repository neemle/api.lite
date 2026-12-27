using Xunit;
using Static = Neemle.ApiLite.Tests.McpSecurityFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpGateBypassRowTests
{
    private const string Upper = "AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE";

    [Theory(DisplayName = "[SEC][UC-047] 802/803 bypass row: an empty or blank permission name is refused at "
                          + "registration and nothing is published, so no call can ask about nothing")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t")]
    public void A_blank_permission_is_not_registered(string permission)
    {
        var rig = new McpGateRig();

        var refused = McpRegistryFixtures.Refusal(() =>
            rig.Registry.Add(McpGateRig.Entry("rt.tool", McpToolAccess.Permission(permission))));

        Assert.Contains("'rt.tool'", refused.Message);
        Assert.Contains("permission name", refused.Message);
        Assert.Equal(0, rig.Registry.Version);
        Assert.True(rig.Registry.Snapshot().IsEmpty);
    }

    [Theory(DisplayName = "[SEC][UC-047] 802/803 bypass row: a caller that is no user (Guid.Empty, text that is not "
                          + "a Guid, blank, missing) is refused for an Authenticated and a Permission entry before "
                          + "the host gate, the stage and the authorizer are reached")]
    [InlineData("00000000-0000-0000-0000-000000000000", ApiHelpers.UnauthorizedText)]
    [InlineData("not-a-guid", CurrentUserRefusal.Text)]
    [InlineData("", CurrentUserRefusal.Text)]
    [InlineData("   ", CurrentUserRefusal.Text)]
    [InlineData(null, ApiHelpers.UnauthorizedText)]
    public void A_caller_that_is_no_user_is_unauthorized(string? caller, string text)
    {
        var rig = new McpGateRig();
        var asked = 0;
        rig.Registry.Add(McpGateRig.Entry("rt.auth", McpToolAccess.Authenticated));
        rig.Registry.Add(McpGateRig.Entry("rt.perm", McpToolAccess.Permission(McpGateRig.Needed), _ =>
        {
            asked++;
            return Task.FromResult(true);
        }));

        var answers = new[] { rig.Call("rt.auth", caller), rig.Call("rt.perm", caller) };

        Assert.All(answers, answer => Assert.Equal(text, answer.Text));
        Assert.All(answers, answer => Assert.True(answer.IsError));
        Assert.Equal(0, asked);
        Assert.Equal(0, Static.Ran);
        Assert.Empty(Static.Order);
        Assert.Empty(Static.Asked);
    }

    [Fact(DisplayName = "[SEC][UC-047] 802/803 bypass row: a Public entry is reached by a caller that is no user, "
                        + "through the stage")]
    public void A_public_entry_needs_no_user()
    {
        var rig = new McpGateRig();
        rig.Registry.Add(McpGateRig.Entry("rt.open", McpToolAccess.Public));

        var answer = rig.Call("rt.open", "not-a-guid");

        Assert.Equal("ran", answer.Text);
        Assert.Equal(["stage", "action"], Static.Order);
    }

    [Fact(DisplayName = "[SEC][UC-047] 802/803 bypass row: the authorizer is asked about the user text exactly as "
                        + "the caller spelt it, with no resource")]
    public void The_authorizer_is_asked_with_the_users_own_text()
    {
        var rig = new McpGateRig();
        rig.Registry.Add(McpGateRig.Entry("rt.perm", McpToolAccess.Permission(McpGateRig.Needed)));

        rig.Call("rt.perm", Upper);

        Assert.Equal([$"{Upper}|{McpGateRig.Needed}|"], Static.Asked);
    }

    [Fact(DisplayName = "[SEC][UC-047] 802/803 bypass row: a host with no authorizer refuses a Permission call "
                        + "Forbidden and never runs the handler")]
    public void A_missing_authorizer_refuses_the_call()
    {
        var rig = new McpGateRig(authorizer: false);
        rig.Registry.Add(McpGateRig.Entry("rt.perm", McpToolAccess.Permission(McpGateRig.Needed)));

        var answer = rig.Call("rt.perm", McpGateRig.User);

        Assert.Equal(ApiHelpers.ForbiddenText, answer.Text);
        Assert.Equal(0, Static.Ran);
        Assert.Equal(["stage"], Static.Order);
    }
}
