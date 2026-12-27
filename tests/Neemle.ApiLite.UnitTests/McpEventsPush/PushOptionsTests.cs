using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushOptionsTests
{
    [Fact(DisplayName = "[UC-045] [APIL-116 AC2] the push options default to 1000, 30000, 1000 and 60000")]
    public void Defaults()
    {
        var options = new McpOptions();

        Assert.Equal((1000, 30000, 1000, 60000), (
            options.EventStreamReadMs, options.EventHeartbeatMs, options.EventHeartbeatMinMs,
            options.EventHeartbeatMaxMs));
    }

    [Theory(DisplayName = "[UC-045] [APIL-116 AC2] each push option is over zero")]
    [InlineData(0)]
    [InlineData(-1)]
    public void Over_zero(int value)
    {
        var options = new McpOptions();

        Action[] sets =
        [
            () => options.EventStreamReadMs = value, () => options.EventHeartbeatMs = value,
            () => options.EventHeartbeatMinMs = value, () => options.EventHeartbeatMaxMs = value,
        ];

        Assert.All(sets, set => Assert.Throws<ArgumentOutOfRangeException>(set));
    }
}
