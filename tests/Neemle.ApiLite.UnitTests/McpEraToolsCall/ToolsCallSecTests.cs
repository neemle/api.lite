using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Static = Neemle.ApiLite.Tests.McpSecurityFixtures;

namespace Neemle.ApiLite.Tests;

// UC-041 [SEC]: the modern tools/call is the legacy call routine, so every gate of the legacy path holds on it with the
// same answer and the action never runs when a gate refuses. Real HTTP; the generated fixture host of APIL-27.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class ToolsCallSecTests
{
    private const string User = "11111111-1111-1111-1111-111111111111";

    private static Task<ToolsCallRig> Anonymous() => Start(withAuthenticator: false);

    private static Task<ToolsCallRig> Signed() => Start(withAuthenticator: true);

    private static async Task<ToolsCallRig> Start(bool withAuthenticator)
    {
        Static.Reset();
        return await ToolsCallRig.StartAsync(
            McpSecurityHarness.DeclaredFixture.Registration,
            services =>
            {
                services.AddSingleton<IAuthorizer, Static.Authorizer>();
                services.AddSingleton<IAdmissionStage, Static.Stage>();
                services.AddSingleton<Static.DeclaredAudit>();
                services.AddSingleton<Static.DeclaredAccess>();
                if (withAuthenticator) services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>();
            });
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-163] AC3 an anonymous modern call of a protected tool answers the legacy "
                          + "refusal text and the action never runs, on either era")]
    [InlineData("mixed.auth")]
    [InlineData("mixed.perm")]
    [InlineData("class.a")]
    public async Task An_anonymous_modern_call_of_a_protected_tool_is_refused_as_on_the_legacy_path(string tool)
    {
        await using var rig = await Anonymous();

        var modern = await rig.ModernAsync(7, tool);
        var legacy = await rig.LegacyAsync(7, tool);

        GoldenJson.AssertByteExact(ToolsCallRig.Refused(7, "Unauthorized", modern: true), modern.Body);
        GoldenJson.AssertByteExact(ToolsCallRig.Refused(7, "Unauthorized", modern: false), legacy.Body);
        Assert.Equal(200, modern.Status);
        Assert.Equal(0, Static.Ran);
        Assert.Empty(Static.Order);
        Assert.Empty(Static.Asked);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-163] AC3 a signed-in caller without the permission is refused as on the legacy "
                        + "path, the authorizer is asked once per call with the caller's own text, the action never runs")]
    public async Task A_caller_without_the_permission_is_refused_as_on_the_legacy_path()
    {
        await using var rig = await Signed();
        Static.Decide = (_, _, _) => false;

        var modern = await rig.ModernAsync(8, "mixed.perm", user: User);
        var legacy = await rig.LegacyAsync(8, "mixed.perm", user: User);

        GoldenJson.AssertByteExact(ToolsCallRig.Refused(8, "Forbidden", modern: true), modern.Body);
        GoldenJson.AssertByteExact(ToolsCallRig.Refused(8, "Forbidden", modern: false), legacy.Body);
        Assert.Equal(0, Static.Ran);
        Assert.Equal([$"{User}|items.write|", $"{User}|items.write|"], Static.Asked);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-163] 802/803 authorization-bypass row: the modern path reaches the gates in the "
                        + "legacy order, a refusing admission stage stops the action on both eras with the same answer, a "
                        + "granted caller reaches it exactly once per call")]
    public async Task The_modern_path_skips_no_gate()
    {
        await using var rig = await Signed();
        Static.Decide = (_, _, _) => true;

        var modernOk = await rig.ModernAsync(9, "mixed.perm", user: User);
        var modernOrder = Static.Order.ToArray();
        var modernRan = Static.Ran;
        Static.Reset();
        var legacyOk = await rig.LegacyAsync(9, "mixed.perm", user: User);
        var legacyOrder = Static.Order.ToArray();

        Assert.Equal(1, modernRan);
        Assert.Equal(1, Static.Ran);
        Assert.Equal(["stage", "permission", "action"], modernOrder);
        Assert.Equal(modernOrder, legacyOrder);
        Assert.Equal(modernOk.Body.Replace("\"resultType\":\"complete\",", "", StringComparison.Ordinal), legacyOk.Body);

        Static.Reset();
        Static.StageAnswer = _ => false;
        var modernStopped = await rig.ModernAsync(10, "mixed.perm", user: User);
        var legacyStopped = await rig.LegacyAsync(10, "mixed.perm", user: User);

        Assert.Equal(0, Static.Ran);
        Assert.Equal(["stage", "stage"], Static.Order);
        Assert.Equal(200, legacyStopped.Status);
        Assert.Equal(200, modernStopped.Status);
        GoldenJson.AssertByteExact(ToolsCallRig.Refused(10, "Forbidden", modern: false), legacyStopped.Body);
        GoldenJson.AssertByteExact(ToolsCallRig.Refused(10, "Forbidden", modern: true), modernStopped.Body);
    }
}
