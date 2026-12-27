using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-137: the generated host leaves the audit hook alone only where McpHost.ApiLiteRefused itself is overridden, by
// the host or by a base of it. A method that only shares the name does not silence it.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class RefusalHookOverrideTests
{
    private const string Tool = """
        public class HookTools
        {
            [Authorize(Scheme = "jwt")]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("hook.jwt", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Run() => Act.Run();
        }
        """;

    private const string OtherMethod = """
        public abstract class AppHost : McpHost
        {
            protected virtual void ApiLiteRefused(int reason) { }
        }
        """;

    private const string RealHook = """
        public abstract class AppHost : McpHost
        {
            protected override Task ApiLiteRefused(
                IServiceProvider services, Guid actor, string entityType, string attempted)
            {
                McpSecurityFixtures.Reached(entityType + " " + attempted);
                return Task.CompletedTask;
            }
        }
        """;

    private static readonly Lazy<McpSecurityHarness.Built> Unrelated = new(() => Build(
        OtherMethod, "public partial class SecMcp : AppHost { protected override void ApiLiteRefused(int r) { } }"));

    private static readonly Lazy<McpSecurityHarness.Built> Inherited = new(() => Build(
        RealHook, "public partial class SecMcp : AppHost;"));

    // The base is declared beside the tools: [McpToolHost] stays on SecMcp.
    private static McpSecurityHarness.Built Build(string baseClass, string host) => McpSecurityHarness.Compile(
        McpSecurityHarness.DeclaredVariant(baseClass + "\n" + Tool)
            .Replace("public partial class SecMcp : McpHost;", host, StringComparison.Ordinal),
        loaded: true);

    [Fact(DisplayName = "[SEC][UC-029] [APIL-137] an override of another method that is named ApiLiteRefused does not "
        + "silence the hand-over to the declared denial audit")]
    public void An_unrelated_override_does_not_silence_the_audit()
    {
        McpSecurityFixtures.Reset();

        var answer = McpSecurityHarness.CallOn(Unrelated.Value, "hook.jwt", "{}", null);

        Assert.Equal((true, "Unauthorized"), (answer.IsError, answer.Text));
        Assert.Equal(
            new PermissionDenialAudit(Guid.Empty, Guid.Empty, null, "mcp.tool", Guid.Empty, "hook.jwt"),
            Assert.Single(McpSecurityFixtures.Denials));
    }

    [Fact(DisplayName = "[UC-029] [APIL-137] an override of ApiLiteRefused in a base of the host is kept")]
    public void An_override_in_a_base_of_the_host_is_kept()
    {
        McpSecurityFixtures.Reset();

        var answer = McpSecurityHarness.CallOn(Inherited.Value, "hook.jwt", "{}", null);

        Assert.Equal((true, "Unauthorized"), (answer.IsError, answer.Text));
        Assert.Contains("mcp.tool hook.jwt", McpSecurityFixtures.Order);
        Assert.Empty(McpSecurityFixtures.Denials);
    }
}
