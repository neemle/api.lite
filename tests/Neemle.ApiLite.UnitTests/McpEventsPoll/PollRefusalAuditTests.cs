using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollRig;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

// APIL-111: a caller with no GUID user id is refused an event type that needs one with none of the application's checks
// asked, so the fact is handed to the [assembly: ApiLiteDenialAudit] method.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class PollRefusalAuditTests
{
    private const string Private = "[McpEvent(\"private\")] [Authorize] public sealed record PrivateEvent(string Id);";

    private static readonly string Forbidden = Failure(-32024, "Forbidden");

    private static readonly Lazy<McpSecurityHarness.Built> Declared = new(() =>
        McpSecurityHarness.Compile(McpSecurityHarness.DeclaredVariant(Private), loaded: true));

    private static PollRig Rig(McpToolSecurity security, bool mapped = true)
    {
        McpSecurityFixtures.Reset();
        var rig = new PollRig(
            services: services => services.AddSingleton<McpSecurityFixtures.DeclaredAudit>(), security: security);
        if (mapped) rig.Services.GetRequiredService<McpBaseCatalogue>().Bind(Declared.Value.Registration);
        return rig;
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111] a poll refused for want of a user id is handed to the declared "
        + "denial audit: no actor, no entity, the event type's name")]
    [InlineData("service-account")]
    [InlineData(null)]
    public async Task A_caller_with_no_user_is_handed_over(string? user)
    {
        using var rig = Rig(new McpToolSecurity(McpToolAccess.Authenticated));

        var answer = await rig.PollAsync(Params(), user);

        Assert.Equal(Forbidden, answer.Body);
        Assert.Equal(
            new PermissionDenialAudit(Guid.Empty, Guid.Empty, null, "mcp.event", Guid.Empty, Orders),
            Assert.Single(McpSecurityFixtures.Denials));
    }

    [Fact(DisplayName = "[UC-045] [APIL-111] a served poll hands nothing to the denial audit")]
    public async Task A_served_poll_hands_nothing()
    {
        using var rig = Rig(new McpToolSecurity(McpToolAccess.Authenticated));

        var answer = await rig.PollAsync(Params(), User);

        Assert.StartsWith(Head, answer.Body, StringComparison.Ordinal);
        Assert.Empty(McpSecurityFixtures.Denials);
    }

    [Fact(DisplayName = "[UC-045] [APIL-111] a refusal of the type's own Gate is the application's and is not handed "
        + "back to it")]
    public async Task A_gates_refusal_hands_nothing()
    {
        using var rig = Rig(new McpToolSecurity(McpToolAccess.Authenticated, _ => Task.FromResult(false)));

        var answer = await rig.PollAsync(Params(), "service-account");

        Assert.Equal(Forbidden, answer.Body);
        Assert.Empty(McpSecurityFixtures.Denials);
    }

    [Fact(DisplayName = "[UC-045] [APIL-111] with no mapped host the refusal stands and nothing is asked")]
    public async Task Without_a_mapped_host_the_refusal_stands()
    {
        using var rig = Rig(new McpToolSecurity(McpToolAccess.Authenticated), mapped: false);

        var answer = await rig.PollAsync(Params(), "service-account");

        Assert.Equal(Forbidden, answer.Body);
        Assert.Empty(McpSecurityFixtures.Denials);
    }

    [Fact(DisplayName = "[UC-045] [APIL-111] the declared audit service is a start-up requirement of an event type "
        + "that needs a caller")]
    public void The_audit_service_is_required()
    {
        var need = Assert.Single(
            Declared.Value.Registration.Requires!, r => r.Service == typeof(McpSecurityFixtures.DeclaredAudit));

        Assert.Contains("(MCP event private)", need.NeededBy, StringComparison.Ordinal);
    }

    // A type with no access is a build error of its own; the requirement must not name it all the same.
    [Fact(DisplayName = "[UC-045] [APIL-111] an event type with no access adds no site to the audit requirement")]
    public void A_type_with_no_access_adds_no_site()
    {
        var text = McpSecurityHarness.Compile(McpSecurityHarness.DeclaredVariant(
            Private + " [McpEvent(\"open\")] public sealed record OpenEvent(string Id);")).RegistrationText;

        Assert.Contains("(MCP event private)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("(MCP event open)", text, StringComparison.Ordinal);
    }
}
