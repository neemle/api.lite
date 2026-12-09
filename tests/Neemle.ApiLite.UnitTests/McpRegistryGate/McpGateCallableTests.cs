using Xunit;
using Static = Neemle.ApiLite.Tests.McpSecurityFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpGateCallableTests
{
    private static McpGateRig Populated()
    {
        var rig = new McpGateRig();
        rig.Registry.Add(McpGateRig.Entry("rt.open", McpToolAccess.Public));
        rig.Registry.Add(McpGateRig.Entry("rt.auth", McpToolAccess.Authenticated));
        rig.Registry.Add(McpGateRig.Entry("rt.perm", McpToolAccess.Permission(McpGateRig.Needed)));
        rig.Registry.Add(McpGateRig.Entry("rt.gated", McpToolAccess.Public, _ => Task.FromResult(true)));
        return rig;
    }

    [Fact(DisplayName = "[SEC][UC-047] a runtime entry that is not plain Public is CALLABLE through its gate and "
                        + "still NOT LISTED: the list shows the generated tools and the plain Public entry only")]
    public void A_protected_entry_is_callable_and_not_listed()
    {
        var rig = Populated();

        var listed = rig.Listed();

        Assert.Contains("rt.open", listed);
        Assert.Contains("open.ping", listed);
        Assert.DoesNotContain("rt.auth", listed);
        Assert.DoesNotContain("rt.perm", listed);
        Assert.DoesNotContain("rt.gated", listed);
        foreach (var name in new[] { "rt.auth", "rt.perm", "rt.gated" })
            Assert.Equal("ran", rig.Call(name, McpGateRig.User).Text);
        Assert.Equal(3, Static.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-047] a Public entry with a host gate is callable through the gate: allowed it "
                        + "runs, denied it is Forbidden; the old refusal of a gated entry is gone")]
    public void A_gated_public_entry_is_callable()
    {
        var rig = new McpGateRig();
        var allowed = true;
        rig.Registry.Add(McpGateRig.Entry("rt.gated", McpToolAccess.Public, _ => Task.FromResult(allowed)));

        var passes = rig.Call("rt.gated", null);
        allowed = false;
        var denied = rig.Call("rt.gated", null);

        Assert.Equal("ran", passes.Text);
        Assert.Equal(ApiHelpers.ForbiddenText, denied.Text);
        Assert.Equal(1, Static.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-047] a protected entry that is removed is unknown again")]
    public void A_removed_protected_entry_is_unknown()
    {
        var rig = Populated();
        rig.Registry.Remove("rt.auth");

        var wire = rig.Raw("rt.auth", McpGateRig.User);

        Assert.Contains("Unknown MCP tool: rt.auth", wire);
        Assert.Equal(0, Static.Ran);
    }
}
