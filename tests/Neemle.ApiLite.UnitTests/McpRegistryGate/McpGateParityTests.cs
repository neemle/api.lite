using Microsoft.AspNetCore.Http;
using Xunit;
using Static = Neemle.ApiLite.Tests.McpSecurityFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpGateParityTests
{
    private static readonly Guid Bound = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private sealed record Observed(
        McpSecurityHarness.Answer Answer, string[] Order, string[] Asked, int Ran, int Status)
    {
        internal string Summary =>
            $"{Answer.IsError}/{Answer.Text}/{Answer.Kind}/{Answer.Wire.Length == 0}/{Status}/{Ran}"
            + $"/{string.Join(",", Order)}/{string.Join(",", Asked)}";
    }

    private static McpToolAccess AccessOf(string kind) => kind switch
    {
        "public" => McpToolAccess.Public,
        "auth" => McpToolAccess.Authenticated,
        _ => McpToolAccess.Permission(McpGateRig.Needed),
    };

    private static void Arrange(string stage, bool grant)
    {
        Static.Decide = (_, _, _) => grant;
        Static.StageAnswer = stage switch
        {
            "admit" => _ => true,
            "silent" => _ => false,
            _ => ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                return false;
            },
        };
    }

    private static Observed Observe(bool runtime, string kind, string? caller, string stage, bool grant)
    {
        var rig = new McpGateRig();
        Arrange(stage, grant);
        rig.Registry.Add(McpGateRig.Entry("rt.tool", AccessOf(kind)));
        var tool = runtime ? "rt.tool" : "mixed." + kind;
        var answer = rig.Call(tool, caller);
        var order = Static.Order.ToArray();
        return new Observed(answer, order, [.. Static.Asked], Static.Ran, rig.Http.Response.StatusCode);
    }

    [Theory(DisplayName = "[SEC][UC-047] a runtime entry and a generated tool of the same access answer the same "
                          + "through the same authorizer and admission stage, and the handler runs only when the "
                          + "generated action does")]
    [InlineData("public", null, true, "admit", "ran", 1, "stage,action")]
    [InlineData("public", null, true, "silent", "Forbidden", 0, "stage")]
    [InlineData("auth", null, true, "admit", "Unauthorized", 0, "")]
    [InlineData("auth", McpGateRig.User, true, "admit", "ran", 1, "stage,action")]
    [InlineData("auth", McpGateRig.User, true, "answers", "", 0, "stage")]
    [InlineData("perm", null, true, "admit", "Unauthorized", 0, "")]
    [InlineData("perm", McpGateRig.User, true, "admit", "ran", 1, "stage,permission,action")]
    [InlineData("perm", McpGateRig.User, false, "admit", "Forbidden", 0, "stage,permission")]
    [InlineData("perm", McpGateRig.User, true, "silent", "Forbidden", 0, "stage")]
    [InlineData("perm", McpGateRig.User, true, "answers", "", 0, "stage")]
    public void The_two_surfaces_answer_alike(
        string kind, string? caller, bool grant, string stage, string text, int ran, string order)
    {
        var generated = Observe(false, kind, caller, stage, grant);
        var runtime = Observe(true, kind, caller, stage, grant);

        Assert.Equal(generated.Summary, runtime.Summary);
        Assert.Equal(text, runtime.Answer.Text);
        Assert.Equal(ran, runtime.Ran);
        Assert.Equal(order, string.Join(",", generated.Order));
        Assert.Equal(order, string.Join(",", runtime.Order));
        if (text is "Unauthorized" or "Forbidden")
            Assert.Equal(generated.Answer.Wire, runtime.Answer.Wire);
    }

    [Fact(DisplayName = "[SEC][UC-047] the generated Unauthorized and Forbidden answers are the REST texts in the "
                        + "Forbidden tool error envelope, and the runtime entry writes the same bytes")]
    public void The_refusal_bytes_are_the_wrappers()
    {
        var unauthorized = Observe(true, "auth", null, "admit", true).Answer;
        var forbidden = Observe(true, "perm", McpGateRig.User, "admit", false).Answer;

        Assert.Equal(ApiHelpers.UnauthorizedText, unauthorized.Text);
        Assert.Equal(ApiHelpers.ForbiddenText, forbidden.Text);
        Assert.Equal("forbidden", unauthorized.Kind);
        Assert.Equal("forbidden", forbidden.Kind);
        Assert.Equal(Observe(false, "auth", null, "admit", true).Answer.Wire, unauthorized.Wire);
        Assert.Equal(Observe(false, "perm", McpGateRig.User, "admit", false).Answer.Wire, forbidden.Wire);
    }

    [Fact(DisplayName = "[SEC][UC-047] a runtime entry with a host gate refuses a denied call as the wrapper's "
                        + "access gate does, before the stage and the permission")]
    public void A_denied_host_gate_is_the_access_gate()
    {
        var generatedRig = new McpGateRig();
        Static.DeniedTenants.Add(Bound);
        var generated = generatedRig.Call("access.tenant", McpGateRig.User, $$"""{"tenantId":"{{Bound}}"}""");
        var generatedOrder = Static.Order.ToArray();
        var runtimeRig = new McpGateRig();
        runtimeRig.Registry.Add(McpGateRig.Entry("rt.tool", McpToolAccess.Permission(McpGateRig.Needed), call =>
        {
            Static.Reached("access");
            return Task.FromResult(false);
        }));

        var runtime = runtimeRig.Call("rt.tool", McpGateRig.User);

        Assert.Equal(generated.Wire, runtime.Wire);
        Assert.Equal(["access"], generatedOrder);
        Assert.Equal(["access"], Static.Order);
        Assert.Equal(0, Static.Ran);
        Assert.Empty(Static.Asked);
    }
}
