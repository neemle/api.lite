using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpToolAccessLegacyHostTests
{
    private sealed class HandWritten : McpHost;

    [Fact(DisplayName = "[APIL-174] a host with no generated tool table answers an empty read-only ToolAccess")]
    public void A_hand_written_host_has_no_rows()
    {
        var table = McpToolAccessProbe.Table(new HandWritten());

        Assert.Empty(table);
        Assert.Throws<NotSupportedException>(() =>
            ((IDictionary<string, McpGeneratedToolAccess>)table).Add("x", default));
        Assert.Same(table, McpToolAccessProbe.Table(new HandWritten()));
    }
}
