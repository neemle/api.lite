using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Static = Neemle.ApiLite.Tests.McpSecurityFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpVisibilityRuntimeParityTests
{
    private static readonly string Plain = VisibilityHost.Plain;
    private static readonly string Granted = VisibilityHost.Granted;
    private const string Tool = "rt.tool";

    private static readonly McpToolAccess Open = McpToolAccess.Public;
    private static readonly McpToolAccess Signed = McpToolAccess.Authenticated;
    private static readonly McpToolAccess Guarded = McpToolAccess.Permission(McpGateRig.Needed);

    public static TheoryData<string, string?, string?, bool, bool> Table => new()
    {
        { "public, anonymous", null, null, true, true },
        { "public, signed in", null, Plain, true, true },
        { "authenticated, anonymous", "a", null, false, true },
        { "authenticated, signed in", "a", Plain, true, true },
        { "authenticated, not a guid", "a", VisibilityHost.NotAGuid, false, true },
        { "permission, anonymous", "p", null, false, true },
        { "permission, holds it", "p", Granted, true, true },
        { "permission, lacks it", "p", Plain, false, true },
        { "permission, not a guid", "p", VisibilityHost.NotAGuid, false, true },
        { "permission, no authorizer", "p", Granted, false, false },
    };

    [Theory(DisplayName = "[SEC][UC-042][APIL-104 AC2a] over ten descriptor and caller rows the list decision through "
                          + "Listed and the runtime call decision through the registry gate agree")]
    [MemberData(nameof(Table))]
    public async Task The_list_and_the_call_decide_alike(
        string label, string? kind, string? caller, bool expectedListed, bool authorizer)
    {
        var access = kind switch { "a" => Signed, "p" => Guarded, _ => Open };
        var rig = new McpGateRig(authorizer);
        Static.Decide = (user, permission, _) => user == Granted && permission == McpGateRig.Needed;
        rig.Registry.Add(McpGateRig.Entry(Tool, access));
        var services = new ServiceCollection();
        if (authorizer) services.AddSingleton<IAuthorizer, Static.Authorizer>();
        await using var provider = services.BuildServiceProvider();
        var invocation = new McpToolInvocation(Tool, provider, new McpCaller(caller), "1", default);

        var listed = await McpVisibility.Listed(access, false, invocation);
        var answer = rig.Call(Tool, caller);

        var refused = answer.IsError && answer.Text is "Unauthorized" or "Forbidden" or CurrentUserRefusal.Text;
        Assert.True(listed == expectedListed, label + ": listed " + listed);
        Assert.True(listed == !refused, label + ": the call answered " + answer.Text);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-104 AC2a] an access nobody declared (the zero value) is allowed to no "
                        + "caller, signed in or not")]
    public async Task The_zero_access_is_allowed_to_nobody()
    {
        await using var provider = new ServiceCollection().BuildServiceProvider();

        foreach (var caller in new string?[] { null, Plain })
        {
            var invocation = new McpToolInvocation(Tool, provider, new McpCaller(caller), "1", default);
            Assert.False(await McpVisibility.Allows(default, invocation));
            Assert.False(await McpVisibility.Listed(default, false, invocation));
        }
    }
}
