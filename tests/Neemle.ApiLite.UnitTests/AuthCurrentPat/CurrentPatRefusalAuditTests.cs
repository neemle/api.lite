using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-138: a tool that cannot run without the caller's token refuses a caller who has none, with no code of the
// application asked for a caller of another credential kind, so the fact is handed to the
// [assembly: ApiLiteDenialAudit] method.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class CurrentPatRefusalAuditTests
{
    private const string User = "11111111-1111-1111-1111-111111111111";

    private const string Tools = """
        public class AuditedPatTools
        {
            [Authorize]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("aud.required", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Required([CurrentPat] ISampleToken token) => Act.Run();

            [Authorize]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("aud.optional", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Optional([CurrentPat] SamplePat? pat) => Act.Run();
        }
        """;

    private static readonly Lazy<McpSecurityHarness.Built> Declared = new(() =>
        McpSecurityHarness.Compile(McpSecurityHarness.DeclaredVariant(Tools), loaded: true));

    private static readonly Lazy<McpSecurityHarness.Built> Undeclared = new(() => McpSecurityHarness.Compile(
        Regex.Replace(McpSecurityHarness.DeclaredVariant(Tools), @"\[assembly: ApiLiteDenialAudit\([^\]]*\]", ""),
        loaded: true));

    private sealed class Tokens(SampleToken? token) : IPatMapper<ISampleToken>
    {
        public PatMapping<ISampleToken>? From(AuthPrincipal principal) =>
            token is null ? null : new PatMapping<ISampleToken>(principal.Subject, token);
    }

    private static McpSecurityHarness.Answer Call(
        McpSecurityHarness.Built built, string tool, CredentialKind kind, SampleToken? token = null)
    {
        McpSecurityFixtures.Reset();
        var provider = new ServiceCollection()
            .AddSingleton<IAdmissionStage, McpSecurityFixtures.Stage>()
            .AddSingleton<McpSecurityFixtures.DeclaredAudit>()
            .AddSingleton<IPatMapper<ISampleToken>>(new Tokens(token))
            .BuildServiceProvider();

        using var request = JsonDocument.Parse(McpCallBody.Of(tool));
        var wire = built.Registration.Create(provider)
            .AnswerAsync(
                "tools/call", request.RootElement.Clone(), "2",
                new McpCaller(User, new AuthPrincipal(User, "pat", kind)), provider, new ApiLiteOptions())
            .GetAwaiter().GetResult();
        return McpSecurityHarness.Read(wire);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-138] a required token that is not there is refused and the refusal is "
        + "handed to the declared denial audit")]
    [InlineData(CredentialKind.Bearer)]
    [InlineData(CredentialKind.Pat)]
    public void A_refusal_is_handed_over(CredentialKind kind)
    {
        var answer = Call(Declared.Value, "aud.required", kind);

        Assert.Equal((true, "Unauthorized"), (answer.IsError, answer.Text));
        Assert.Equal(
            new PermissionDenialAudit(Guid.Parse(User), Guid.Empty, null, "mcp.tool", Guid.Empty, "aud.required"),
            Assert.Single(McpSecurityFixtures.Denials));
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[UC-031] [APIL-138] a tool that runs, with its token or without one it may do without, hands "
        + "nothing to the denial audit")]
    public void A_served_call_hands_nothing()
    {
        var required = Call(Declared.Value, "aud.required", CredentialKind.Pat, new SampleToken("owner"));
        Assert.False(required.IsError, required.Wire);
        Assert.Empty(McpSecurityFixtures.Denials);

        var optional = Call(Declared.Value, "aud.optional", CredentialKind.Bearer);
        Assert.False(optional.IsError, optional.Wire);
        Assert.Empty(McpSecurityFixtures.Denials);
    }

    [Fact(DisplayName = "[UC-031] [APIL-138] the declared audit service is a start-up requirement of a tool that "
        + "cannot run without a token")]
    public void The_audit_service_is_required()
    {
        var need = Assert.Single(
            Declared.Value.Registration.Requires!, r => r.Service == typeof(McpSecurityFixtures.DeclaredAudit));

        Assert.Contains("(MCP tool aud.required)", need.NeededBy, StringComparison.Ordinal);
        Assert.DoesNotContain("aud.optional", need.NeededBy, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-138] with no declared audit the refusal stands and nothing is asked")]
    public void Without_a_declaration_the_refusal_stands()
    {
        var answer = Call(Undeclared.Value, "aud.required", CredentialKind.Bearer);

        Assert.Equal((true, "Unauthorized"), (answer.IsError, answer.Text));
        Assert.Empty(McpSecurityFixtures.Denials);
    }
}
