// 803 provenance: APIL-137, pass FULL, round 1.
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
public sealed class RefusalOverrideCollisionTests
{
    [Fact]
    public async Task Unrelated_override_does_not_suppress_scheme_audit()
    {
        const string tools = """
            public class Tools
            {
                [Authorize(Scheme = "jwt")]
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("audit.jwt", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Run() => Act.Run();
            }
            """;

        var source = McpSecurityHarness.DeclaredVariant(tools).Replace(
            "public partial class SecMcp : McpHost;",
            """
            public abstract class AppHost : McpHost
            {
                protected virtual void ApiLiteRefused(int reason) { }
            }

            public partial class SecMcp : AppHost
            {
                protected override void ApiLiteRefused(int reason) { }
            }
            """,
            StringComparison.Ordinal);

        var built = McpSecurityHarness.Compile(source, loaded: true);
        McpSecurityFixtures.Reset();
        using var services = new ServiceCollection()
            .AddSingleton<IAdmissionStage, McpSecurityFixtures.Stage>()
            .AddSingleton<McpSecurityFixtures.DeclaredAudit>()
            .BuildServiceProvider();
        const string user = "11111111-1111-1111-1111-111111111111";
        using var request = JsonDocument.Parse(McpCallBody.Of("audit.jwt"));

        await built.Registration.Create(services).AnswerAsync(
            "tools/call", request.RootElement.Clone(), "2",
            new McpCaller(user, new AuthPrincipal(user, "key", CredentialKind.Bearer)),
            services, new ApiLiteOptions());

        Assert.Single(McpSecurityFixtures.Denials);
    }
}
