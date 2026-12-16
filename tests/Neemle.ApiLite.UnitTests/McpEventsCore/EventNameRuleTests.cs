using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EventsCoreFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventNameRuleTests
{
    private readonly EventsSignalRecorder signal = new();

    private InMemoryMcpEventTypeRegistry Registry() => new(() => McpEventDelivery.Poll, signal);

    private static void Collides(Action refused, string added, string existing)
    {
        var message = Refusal(refused).Message;

        Assert.Contains($"'{added}'", message, StringComparison.Ordinal);
        Assert.Contains($"'{existing}'", message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC8] McpEventNames.Comparer is StringComparer.OrdinalIgnoreCase")]
    public void The_comparer_is_ordinal_ignore_case()
    {
        Assert.Same(StringComparer.OrdinalIgnoreCase, McpEventNames.Comparer);
        Assert.True(McpEventNames.Comparer.Equals("Orders", "orders"));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC8] 'Orders' and 'orders' in ONE batch are refused naming both and "
                        + "nothing is published")]
    public void A_pair_in_one_batch_is_refused()
    {
        var registry = Registry();

        Collides(
            () => registry.Apply([McpEventTypeChange.Add(Type("Orders")), McpEventTypeChange.Add(Type("orders"))]),
            "orders", "Orders");
        Assert.Equal(0, registry.Version);
        Assert.Empty(signal.Published);
        Assert.True(registry.Snapshot().IsEmpty);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC8] the same pair against an existing runtime entry is refused, "
                        + "in either order, and the entry stands")]
    public void A_pair_against_an_existing_entry_is_refused()
    {
        var registry = Registry();
        registry.Add(Type("Orders"));

        Collides(() => registry.Add(Type("orders")), "orders", "Orders");
        Collides(() => registry.Add(Type("ORDERS")), "ORDERS", "Orders");
        Assert.Equal(["Orders"], Names(registry.Snapshot()));
        Assert.Equal(1, registry.Version);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC8] the same pair against an entry seeded at start-up the way the "
                        + "attribute leaf will (a spy calling the registry before any runtime caller) is refused")]
    public void A_pair_against_a_seeded_entry_is_refused()
    {
        using var provider = new ServiceCollection().AddApiLite().BuildServiceProvider();
        var registry = provider.GetRequiredService<IMcpEventTypeRegistry>();
        new SeedingSpy().Seed(registry, Type("Orders"));

        Collides(() => registry.Add(Type("orders")), "orders", "Orders");
        Assert.Equal(["Orders"], Names(registry.Snapshot()));
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC8] two distinct names are accepted and listed in the one comparer's "
                        + "order")]
    public void Distinct_names_are_accepted()
    {
        var registry = Registry();

        registry.Apply([McpEventTypeChange.Add(Type("orders")), McpEventTypeChange.Add(Type("Alerts"))]);

        Assert.Equal(["Alerts", "orders"], Names(registry.Snapshot()));
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC8] a tool and an event type of the same name coexist: the namespaces are "
                        + "separate")]
    public void A_tool_and_an_event_type_coexist()
    {
        using var provider = new ServiceCollection().AddApiLite().BuildServiceProvider();
        var tools = provider.GetRequiredService<IMcpToolRegistry>();
        var events = provider.GetRequiredService<IMcpEventTypeRegistry>();
        var tool = new McpRuntimeTool(
            new McpToolSpec("alarm", "a tool", []), null, new McpToolSecurity(McpToolAccess.Public),
            _ => Task.FromResult("{}"));

        tools.Add(tool);
        events.Add(Type("alarm"));
        events.Add(Type("Alarm2"));

        Assert.Equal("alarm", Assert.Single(tools.Snapshot().Added).Key);
        Assert.Equal(["alarm", "Alarm2"], Names(events.Snapshot()));
        Assert.Equal(1, tools.Version);
        Assert.Equal(2, events.Version);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC8] two writers racing for the pair: the loser is checked again "
                        + "against what the winner published and is refused, never both admitted")]
    public void Racing_writers_cannot_both_be_admitted()
    {
        var registry = Registry();
        registry.BeforePublish = () =>
        {
            registry.BeforePublish = null;
            registry.Add(Type("orders"));
        };

        Collides(() => registry.Add(Type("Orders")), "Orders", "orders");

        Assert.Equal(["orders"], Names(registry.Snapshot()));
        Assert.Equal(1, registry.Version);
        Assert.Equal([McpSignalKind.EventsChanged], signal.Published);
    }

    private sealed class SeedingSpy
    {
        internal void Seed(IMcpEventTypeRegistry registry, McpEventType attributeDeclared) =>
            registry.Apply([McpEventTypeChange.Add(attributeDeclared)]);
    }
}
