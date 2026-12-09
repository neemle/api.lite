using Xunit;
using Static = Neemle.ApiLite.Tests.McpSecurityFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpGateHostGateTests
{
    private const string Failure = "boom-detail";

    private static Func<McpToolInvocation, Task<bool>>? Gate(string mode, List<McpToolInvocation> seen) => mode switch
    {
        "none" => null,
        "allow" => call => Seen(call, seen, true),
        "deny" => call => Seen(call, seen, false),
        "throw" => call => throw new InvalidOperationException(Failure),
        "late" => async call =>
        {
            await Task.Yield();
            throw new InvalidOperationException(Failure);
        },
        _ => _ => null!,
    };

    private static Task<bool> Seen(McpToolInvocation call, List<McpToolInvocation> seen, bool answer)
    {
        seen.Add(call);
        return Task.FromResult(answer);
    }

    [Theory(DisplayName = "[SEC][UC-047] the host gate delegate: allow passes, deny and every failure are the "
                          + "Forbidden tool error with no exception text, no delegate is no host check, and the "
                          + "handler runs only when the gate allowed")]
    [InlineData("public", "none", "ran", 1)]
    [InlineData("public", "allow", "ran", 1)]
    [InlineData("public", "deny", "Forbidden", 0)]
    [InlineData("public", "throw", "Forbidden", 0)]
    [InlineData("public", "late", "Forbidden", 0)]
    [InlineData("public", "nulltask", "Forbidden", 0)]
    [InlineData("auth", "allow", "ran", 1)]
    [InlineData("auth", "throw", "Forbidden", 0)]
    [InlineData("perm", "allow", "ran", 1)]
    [InlineData("perm", "late", "Forbidden", 0)]
    public void The_host_gate_decides_after_the_access(string kind, string mode, string text, int ran)
    {
        var rig = new McpGateRig();
        var seen = new List<McpToolInvocation>();
        var access = kind switch
        {
            "public" => McpToolAccess.Public,
            "auth" => McpToolAccess.Authenticated,
            _ => McpToolAccess.Permission(McpGateRig.Needed),
        };
        rig.Registry.Add(McpGateRig.Entry("rt.tool", access, Gate(mode, seen)));

        var answer = rig.Call("rt.tool", McpGateRig.User);

        Assert.Equal(text, answer.Text);
        Assert.Equal(ran, Static.Ran);
        Assert.DoesNotContain(Failure, answer.Wire);
        Assert.DoesNotContain("InvalidOperationException", answer.Wire);
        Assert.DoesNotContain("   at ", answer.Wire);
    }

    [Fact(DisplayName = "[SEC][UC-047] the host gate is given the invocation of the call, is asked once, and a "
                        + "denied call reaches neither the admission stage nor the permission")]
    public void A_denied_call_stops_at_the_gate()
    {
        var rig = new McpGateRig();
        var seen = new List<McpToolInvocation>();
        rig.Registry.Add(McpGateRig.Entry(
            "rt.tool", McpToolAccess.Permission(McpGateRig.Needed), Gate("deny", seen)));

        rig.Call("rt.tool", McpGateRig.User, """{}""");

        var call = Assert.Single(seen);
        Assert.Equal("rt.tool", call.Name);
        Assert.Equal(McpGateRig.User, call.Caller.UserId);
        Assert.Equal("2", call.RpcId);
        Assert.Empty(Static.Order);
        Assert.Empty(Static.Asked);
    }

    [Fact(DisplayName = "[SEC][UC-047] a call refused for having no user never asks the host gate")]
    public void An_anonymous_call_never_reaches_the_gate()
    {
        var rig = new McpGateRig();
        var seen = new List<McpToolInvocation>();
        rig.Registry.Add(McpGateRig.Entry("rt.tool", McpToolAccess.Authenticated, Gate("allow", seen)));

        var answer = rig.Call("rt.tool", null);

        Assert.Equal(ApiHelpers.UnauthorizedText, answer.Text);
        Assert.Empty(seen);
        Assert.Equal(0, Static.Ran);
    }
}
