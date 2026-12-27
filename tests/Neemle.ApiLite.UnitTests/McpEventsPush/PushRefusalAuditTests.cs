using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

// APIL-116: a stream opened with no user id on a public type ends when the type comes to need one. The library decides
// that itself, so the fact is handed to the [assembly: ApiLiteDenialAudit] method before the stream is told.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class PushRefusalAuditTests
{
    private const string Private = "[McpEvent(\"private\")] [Authorize] public sealed record PrivateEvent(string Id);";

    private static readonly Lazy<McpSecurityHarness.Built> Declared = new(() =>
        McpSecurityHarness.Compile(McpSecurityHarness.DeclaredVariant(Private), loaded: true));

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116] a stream ended for want of a user id is handed to the declared denial "
                        + "audit once: no actor, no entity, the event type's name")]
    public async Task A_stream_ended_for_want_of_a_user_is_handed_over()
    {
        McpSecurityFixtures.Reset();
        using var rig = new PushRig(
            services: services => services.AddSingleton<McpSecurityFixtures.DeclaredAudit>());
        rig.Poll.Services.GetRequiredService<McpBaseCatalogue>().Bind(Declared.Value.Registration);
        var call = await rig.ActiveAsync(new PushAsk(Params()) { User = null });
        Assert.Empty(McpSecurityFixtures.Denials);

        rig.Registry.Apply([McpEventTypeChange.Remove(PollRig.Orders)]);
        rig.Registry.Add(EventsCoreFixtures.Type(
            PollRig.Orders, new McpToolSecurity(McpToolAccess.Authenticated), McpEventDelivery.Push));
        await rig.PublishAsync("evt_1");
        await rig.TickAsync();

        await call.TerminatedAsync(PushRig.Revoked);
        Assert.Equal(
            new PermissionDenialAudit(Guid.Empty, Guid.Empty, null, "mcp.event", Guid.Empty, PollRig.Orders),
            Assert.Single(McpSecurityFixtures.Denials));
    }
}
