using Xunit;

namespace Neemle.ApiLite.Tests;

// The attribute is made directly and carried by no type here: the generator reads the types of every assembly that
// references the library, this one too, so a carrier would become an event type of every fixture.
[Trait("Layer", "Unit")]
public sealed class EventAttributeSurfaceTests
{
    [Fact(DisplayName = "[UC-045] [APIL-114 AC1] the event attribute keeps its name and named properties, defaults "
                        + "them to no description, the host's delivery and no arguments, and is for classes only")]
    public void The_event_attribute()
    {
        var stated = new McpEventAttribute("a")
        {
            Description = "d", Delivery = McpEventDelivery.Push, Arguments = typeof(int),
        };
        var plain = new McpEventAttribute("b");
        var usage = (AttributeUsageAttribute)Assert.Single(
            typeof(McpEventAttribute).GetCustomAttributes(typeof(AttributeUsageAttribute), false));

        Assert.Equal(("a", "d", McpEventDelivery.Push), (stated.Name, stated.Description, stated.Delivery));
        Assert.Equal(typeof(int), stated.Arguments);
        Assert.Equal(("b", "", default(McpEventDelivery)), (plain.Name, plain.Description, plain.Delivery));
        Assert.Null(plain.Arguments);
        Assert.Equal((AttributeTargets.Class, false), (usage.ValidOn, usage.Inherited));
    }
}
