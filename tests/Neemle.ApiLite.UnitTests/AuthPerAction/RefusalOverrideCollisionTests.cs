// 803 provenance: APIL-137, pass FULL, round 2.
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class RefusalOverrideCollisionTests
{
    private const string Tool = """
        public class HookTools
        {
            [Authorize(Scheme = "jwt")]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("hook.jwt", Description = "d", Mask = "m",
                View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Run() => Act.Run();
        }
        """;

    private const string UnrelatedBase = """
        public abstract class AppHost : McpHost
        {
            protected virtual void ApiLiteRefused(int reason) { }
        }
        """;

    private const string ShadowingBase = """
        public abstract class AppHost : McpHost
        {
            protected new virtual Task ApiLiteRefused(
                IServiceProvider services, Guid actor, string entityType, string attempted)
                => Task.CompletedTask;
        }
        """;

    [Theory]
    [InlineData(false)]
    public void A_different_virtual_slot_does_not_suppress_the_audit(bool sameSignature)
    {
        var baseClass = sameSignature ? ShadowingBase : UnrelatedBase;
        var host = sameSignature
            ? "public partial class SecMcp : AppHost;"
            : """
              public partial class SecMcp : AppHost
              {
                  protected override void ApiLiteRefused(int reason) { }
              }
              """;

        var source = McpSecurityHarness.DeclaredVariant(baseClass + "\n" + Tool)
            .Replace("public partial class SecMcp : McpHost;", host, StringComparison.Ordinal);
        var built = McpSecurityHarness.Compile(source, loaded: true);
        McpSecurityFixtures.Reset();

        var answer = McpSecurityHarness.CallOn(built, "hook.jwt", "{}", null);

        Assert.Equal((true, "Unauthorized"), (answer.IsError, answer.Text));
        Assert.Equal(
            new PermissionDenialAudit(Guid.Empty, Guid.Empty, null, "mcp.tool", Guid.Empty, "hook.jwt"),
            Assert.Single(McpSecurityFixtures.Denials));
    }
}
