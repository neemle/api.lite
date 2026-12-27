using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

// APIL-118: a subscription needs a signed-in caller. The library refuses one without itself, none of the application's
// checks asked, so the fact is handed to the [assembly: ApiLiteDenialAudit] method, as a refused poll is (APIL-111).
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class WebhookRefusalAuditTests
{
    private const string Private = "[McpEvent(\"private\")] [Authorize] public sealed record PrivateEvent(string Id);";

    private static readonly string Forbidden = Failure(-32024, "Forbidden");

    private static readonly Lazy<McpSecurityHarness.Built> Declared = new(() =>
        McpSecurityHarness.Compile(McpSecurityHarness.DeclaredVariant(Private), loaded: true));

    private static readonly PermissionDenialAudit Row =
        new(Guid.Empty, Guid.Empty, null, "mcp.event", Guid.Empty, "orders");

    [Theory(DisplayName = "[SEC][UC-045] [APIL-118] a subscribe or unsubscribe with no user id is handed to the "
                          + "declared denial audit: no actor, no entity, the registered name of the event type")]
    [InlineData("events/subscribe", "orders", null, true)]
    [InlineData("events/subscribe", "orders", "", true)]
    [InlineData("events/subscribe", "ORDERS", "00000000-0000-0000-0000-000000000000", true)]
    [InlineData("events/subscribe", "orders", null, false)]
    [InlineData("events/unsubscribe", "orders", null, true)]
    [InlineData("events/unsubscribe", "ORDERS", "", true)]
    [InlineData("events/unsubscribe", "orders", null, false)]
    public async Task A_caller_with_no_user_is_handed_over(string method, string name, string? user, bool needsUser)
    {
        using var rig = new Rig(needsUser ? McpToolAccess.Authenticated : McpToolAccess.Public);

        var answer = await rig.CallAsync(method, name, user);

        Assert.Equal(Forbidden, answer.Body);
        Assert.Equal(Row, Assert.Single(McpSecurityFixtures.Denials));
        Assert.Empty(rig.Endpoint.Requests);
        Assert.Empty(await rig.HeldAsync());
    }

    [Theory(DisplayName = "[UC-045] [APIL-118] a name that no event type has is refused and hands nothing over")]
    [InlineData("events/subscribe")]
    [InlineData("events/unsubscribe")]
    public async Task An_unknown_name_hands_nothing(string method)
    {
        using var rig = new Rig(McpToolAccess.Authenticated);

        var answer = await rig.CallAsync(method, "no-such-type", null);

        Assert.Equal(Forbidden, answer.Body);
        Assert.Empty(McpSecurityFixtures.Denials);
    }

    [Fact(DisplayName = "[UC-045] [APIL-118] a served subscribe and unsubscribe hand nothing to the denial audit")]
    public async Task A_served_subscription_hands_nothing()
    {
        using var rig = new Rig(McpToolAccess.Authenticated);

        var subscribed = await rig.CallAsync("events/subscribe", "orders", IntakeRig.User);
        var removed = await rig.CallAsync("events/unsubscribe", "orders", IntakeRig.User);

        Assert.DoesNotContain("\"error\"", subscribed.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"error\"", removed.Body, StringComparison.Ordinal);
        Assert.Empty(McpSecurityFixtures.Denials);
    }

    private sealed class Rig : IDisposable
    {
        private readonly ManualTimeProvider clock = new();

        private readonly ServiceProvider provider;

        internal Rig(McpToolAccess access)
        {
            McpSecurityFixtures.Reset();
            var collection = new ServiceCollection().AddLogging().AddApiLite(options =>
            {
                options.Mcp.Events = true;
                options.Mcp.EventDelivery = McpEventDelivery.Poll | McpEventDelivery.Webhook;
                options.Mcp.EventCursorKey = EventSourceRig.Key;
                options.Mcp.TimeProvider = clock;
                LegacyPinHost.Configure(options);
            });
            collection.AddSingleton<IMcpWebhookClient>(Endpoint);
            collection.AddSingleton<McpSecurityFixtures.DeclaredAudit>();
            provider = collection.BuildServiceProvider();
            provider.GetRequiredService<IMcpEventTypeRegistry>().Add(EventsCoreFixtures.Type(
                "orders", new McpToolSecurity(access), McpEventDelivery.Webhook));
            provider.GetRequiredService<McpBaseCatalogue>().Bind(Declared.Value.Registration);
        }

        internal CallbackDouble Endpoint { get; } = new();

        internal Task<(int Status, string Body)> CallAsync(string method, string name, string? user)
        {
            var context = new DefaultHttpContext { RequestServices = provider };
            provider.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
            var parameters = method == "events/subscribe"
                ? IntakeRig.Subscribe(name)
                : IntakeRig.Unsubscribe(name);
            return McpDispatch.CallAsync(context, Request(method, parameters), user);
        }

        internal async Task<IReadOnlyList<McpWebhookSubscription>> HeldAsync() =>
            await provider.GetRequiredService<IMcpWebhookStore>().ListActiveAsync(clock.GetUtcNow());

        public void Dispose() => provider.Dispose();
    }
}
