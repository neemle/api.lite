using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventsOptionsTests
{
    [Fact(DisplayName = "[UC-045] [APIL-108 AC7] the host enables Poll by default and may enable any non-empty set")]
    public void The_enabled_modes_default_to_poll()
    {
        var options = new McpOptions();

        Assert.Equal(McpEventDelivery.Poll, options.EventDelivery);
        options.EventDelivery = McpEventDelivery.Push | McpEventDelivery.Webhook;
        Assert.Equal(McpEventDelivery.Push | McpEventDelivery.Webhook, options.EventDelivery);
    }

    [Theory(DisplayName = "[UC-045] [APIL-108 AC7] an empty set or an unknown mode cannot be enabled")]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(-1)]
    public void An_invalid_set_is_refused(int modes) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new McpOptions().EventDelivery = (McpEventDelivery)modes);

    [Theory(DisplayName = "[UC-045] [APIL-108 AC1] the wire names of the delivery modes, in the fixed order")]
    [InlineData(McpEventDelivery.Poll, "poll")]
    [InlineData(McpEventDelivery.Push, "push")]
    [InlineData(McpEventDelivery.Webhook, "webhook")]
    [InlineData(McpEventDelivery.Poll | McpEventDelivery.Webhook, "poll,webhook")]
    [InlineData(McpEventDelivery.Push | McpEventDelivery.Webhook | McpEventDelivery.Poll, "poll,push,webhook")]
    public void The_modes_are_named(McpEventDelivery modes, string names) =>
        Assert.Equal(names, string.Join(',', McpEventDeliveries.Names(modes)));

    [Fact(DisplayName = "[UC-045] [APIL-108 AC7] the registry reads the modes the host enabled when it is asked, so a "
                        + "later change of the option is seen")]
    public void The_registry_reads_the_option_live()
    {
        using var provider = new ServiceCollection().AddApiLite().BuildServiceProvider();
        var registry = provider.GetRequiredService<IMcpEventTypeRegistry>();
        var wide = EventsCoreFixtures.Type("wide", delivery: McpEventDelivery.Push);

        Assert.Throws<McpRegistryException>(() => registry.Add(wide));
        provider.GetRequiredService<ApiLiteOptions>().Mcp.EventDelivery = McpEventDelivery.Push;

        Assert.Equal(1, registry.Add(wide));
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC5] the default registry is the in-memory one, also without a signal")]
    public void The_default_registry_wiring()
    {
        using var provider = new ServiceCollection().AddApiLite().BuildServiceProvider();
        var services = new ServiceCollection().AddApiLite();
        services.RemoveAll<IMcpChangeSignal>();
        using var quiet = services.BuildServiceProvider();

        Assert.IsType<InMemoryMcpEventTypeRegistry>(provider.GetRequiredService<IMcpEventTypeRegistry>());
        Assert.IsType<InMemoryMcpEventTypeRegistry>(quiet.GetRequiredService<IMcpEventTypeRegistry>());
        Assert.True(provider.GetRequiredService<McpModernMethodTable>().TryGet("events/list", out _));
    }
}
