using System.Text.RegularExpressions;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-137: with no [assembly: ApiLiteDenialAudit] there is nothing to hand an unasked refusal to, and the call is
// refused all the same.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpEmptyRootRefusalTests
{
    private const string Tool = """
        public class ScopeTools
        {
            [Authorize]
            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
            [McpTool("empty.scope", Description = "d", Mask = "m",
                View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Run(Guid scopeId) => Act.Run();
        }
        """;

    [Fact(DisplayName = "[SEC][APIL-137] a host that declares no denial audit refuses an empty parent as before")]
    public void A_host_without_an_audit_refuses()
    {
        var built = Compile(
            Regex.Replace(DeclaredVariant(Tool), @"\[assembly: ApiLiteDenialAudit\([^\]]*\]", ""), loaded: true);
        Reset();
        var scope = Guid.Parse("33333333-3333-3333-3333-333333333333");
        ScopeTenants[scope] = Guid.Empty;

        var answer = CallOn(
            built, "empty.scope", "{\"scopeId\":\"" + scope + "\"}", "11111111-1111-1111-1111-111111111111");

        Assert.Equal((true, "Forbidden"), (answer.IsError, answer.Text));
        Assert.Empty(Asked);
        Assert.Empty(Denials);
    }
}
