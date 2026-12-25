using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventAttributeSurfaceTests
{
    [McpEvent("a", Description = "d", Delivery = McpEventDelivery.Push, Arguments = typeof(int))]
    private sealed class Stated;

    [McpEvent("b")]
    private sealed class Plain;

    private static McpEventAttribute Of(Type type) =>
        (McpEventAttribute)Assert.Single(type.GetCustomAttributes(typeof(McpEventAttribute), false));

    [Fact(DisplayName = "[UC-045] [APIL-114 AC1] the event attribute keeps its name and named properties, and defaults "
                        + "them to no description, the host's delivery and no arguments")]
    public void The_event_attribute()
    {
        var stated = Of(typeof(Stated));
        var plain = Of(typeof(Plain));

        Assert.Equal(("a", "d", McpEventDelivery.Push), (stated.Name, stated.Description, stated.Delivery));
        Assert.Equal(typeof(int), stated.Arguments);
        Assert.Equal(("b", "", default(McpEventDelivery)), (plain.Name, plain.Description, plain.Delivery));
        Assert.Null(plain.Arguments);
    }
}
