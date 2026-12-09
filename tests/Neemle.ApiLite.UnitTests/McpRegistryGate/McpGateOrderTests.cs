using Xunit;
using Static = Neemle.ApiLite.Tests.McpSecurityFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpGateOrderTests
{
    private static readonly Guid Bound = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static string[] Generated(bool access, bool stage, bool grant)
    {
        var rig = new McpGateRig();
        Static.Member = access;
        Static.StageAnswer = _ => stage;
        Static.Decide = (_, _, _) => grant;
        rig.Call("order.all", McpGateRig.User, $$"""{"tenantId":"{{Bound}}"}""");
        return [.. Static.Order.Where(x => x != "tenancy")];
    }

    private static string[] Runtime(bool access, bool stage, bool grant)
    {
        var rig = new McpGateRig();
        Static.StageAnswer = _ => stage;
        Static.Decide = (_, _, _) => grant;
        rig.Registry.Add(McpGateRig.Entry("rt.tool", McpToolAccess.Permission(McpGateRig.Needed), _ =>
        {
            Static.Reached("access");
            return Task.FromResult(access);
        }));
        rig.Call("rt.tool", McpGateRig.User);
        return [.. Static.Order];
    }

    [Theory(DisplayName = "[SEC][UC-047] a runtime call reaches the host gate, the admission stage, the permission "
                          + "and the handler in the order the generated wrapper at origin/main 64ceb0b does, and "
                          + "stops at the first refusal")]
    [InlineData(true, true, true, "access,stage,permission,action")]
    [InlineData(false, true, true, "access")]
    [InlineData(true, false, true, "access,stage")]
    [InlineData(true, true, false, "access,stage,permission")]
    public void The_gates_are_reached_in_the_wrappers_order(bool access, bool stage, bool grant, string expected)
    {
        var generated = Generated(access, stage, grant);
        var runtime = Runtime(access, stage, grant);

        Assert.Equal(expected, string.Join(",", generated));
        Assert.Equal(generated, runtime);
    }
}
