// 803 provenance: APIL-111, pass FULL, round 1.
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
public sealed class DynamicEventAuditRequirementTests
{
    [Fact]
    public void Host_that_can_audit_runtime_events_requires_the_service()
    {
        const string tool = """
            public class Tools
            {
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("open.ping", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Ping() => Act.Run();
            }
            """;

        var built = McpSecurityHarness.Compile(
            McpSecurityHarness.DeclaredVariant(tool), loaded: true);

        Assert.Contains(
            built.Registration.Requires ?? [],
            requirement => requirement.Service == typeof(McpSecurityFixtures.DeclaredAudit));
    }
}
