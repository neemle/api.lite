using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-137: a tool call refused for its caller's provider is the library's own refusal, with no code of the
// application asked, so the fact is handed to the [assembly: ApiLiteDenialAudit] method.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class SchemeRefusalAuditTests
{
    private const string User = "11111111-1111-1111-1111-111111111111";

    private const string Tools = """
        public class AuditedSchemeTools
        {
            [Authorize(Scheme = "jwt")]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("aud.jwt", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> JwtTool() => Act.Run();
        }
        """;

    private const string OwnOverride = """
        public partial class SecMcp : McpHost
        {
            protected override Task ApiLiteRefused(
                IServiceProvider services, Guid actor, string entityType, string attempted)
            {
                McpSecurityFixtures.Reached(entityType + " " + attempted);
                return Task.CompletedTask;
            }
        }
        """;

    private static readonly Lazy<McpSecurityHarness.Built> Declared = new(() =>
        McpSecurityHarness.Compile(McpSecurityHarness.DeclaredVariant(Tools), loaded: true));

    private static readonly Lazy<McpSecurityHarness.Built> Undeclared = new(() => McpSecurityHarness.Compile(
        Regex.Replace(McpSecurityHarness.DeclaredVariant(Tools), @"\[assembly: ApiLiteDenialAudit\([^\]]*\]", ""),
        loaded: true));

    private static readonly Lazy<McpSecurityHarness.Built> Overriding = new(() => McpSecurityHarness.Compile(
        McpSecurityHarness.DeclaredVariant(Tools).Replace(
            "public partial class SecMcp : McpHost;", OwnOverride, StringComparison.Ordinal),
        loaded: true));

    private static McpSecurityHarness.Answer Call(McpSecurityHarness.Built built, string? user, string scheme)
    {
        McpSecurityFixtures.Reset();
        var provider = new ServiceCollection()
            .AddSingleton<IAdmissionStage, McpSecurityFixtures.Stage>()
            .AddSingleton<McpSecurityFixtures.DeclaredAudit>()
            .BuildServiceProvider();
        var principal = user is null ? null : new AuthPrincipal(user, scheme, CredentialKind.Bearer);

        using var request = JsonDocument.Parse(McpCallBody.Of("aud.jwt"));
        var wire = built.Registration.Create(provider)
            .AnswerAsync(
                "tools/call", request.RootElement.Clone(), "2", new McpCaller(user, principal), provider,
                new ApiLiteOptions())
            .GetAwaiter().GetResult();
        return McpSecurityHarness.Read(wire);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-137] a scheme refusal of a tool call is handed to the declared denial "
        + "audit: the caller's user id or none, no entity, the tool's name")]
    [InlineData(User)]
    [InlineData(null)]
    public void A_scheme_refusal_is_handed_over(string? user)
    {
        var answer = Call(Declared.Value, user, "key");

        Assert.Equal((true, "Unauthorized"), (answer.IsError, answer.Text));
        var actor = user is null ? Guid.Empty : Guid.Parse(user);
        Assert.Equal(
            new PermissionDenialAudit(actor, Guid.Empty, null, "mcp.tool", Guid.Empty, "aud.jwt"),
            Assert.Single(McpSecurityFixtures.Denials));
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[UC-029] [APIL-137] a call of an allowed provider hands nothing to the denial audit")]
    public void An_allowed_call_hands_nothing()
    {
        var answer = Call(Declared.Value, User, "jwt");

        Assert.False(answer.IsError, answer.Wire);
        Assert.Empty(McpSecurityFixtures.Denials);
    }

    [Fact(DisplayName = "[UC-029] [APIL-137] the declared audit service is a start-up requirement of a host with a "
        + "restricted tool")]
    public void The_audit_service_is_required()
    {
        var need = Assert.Single(
            Declared.Value.Registration.Requires!, r => r.Service == typeof(McpSecurityFixtures.DeclaredAudit));

        Assert.Contains("(MCP tool aud.jwt)", need.NeededBy, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-137] with no declared audit the refusal stands and nothing is asked")]
    public void Without_a_declaration_the_refusal_stands()
    {
        var answer = Call(Undeclared.Value, User, "key");

        Assert.Equal((true, "Unauthorized"), (answer.IsError, answer.Text));
        Assert.Empty(McpSecurityFixtures.Denials);
        Assert.DoesNotContain(
            Undeclared.Value.Registration.Requires ?? [],
            r => r.Service == typeof(McpSecurityFixtures.DeclaredAudit));
    }

    [Fact(DisplayName = "[UC-029] [APIL-137] a host that overrides ApiLiteRefused itself keeps its own")]
    public void A_hosts_own_override_is_kept()
    {
        var answer = Call(Overriding.Value, User, "key");

        Assert.Equal((true, "Unauthorized"), (answer.IsError, answer.Text));
        Assert.Contains("mcp.tool aud.jwt", McpSecurityFixtures.Order);
        Assert.Empty(McpSecurityFixtures.Denials);
    }
}
