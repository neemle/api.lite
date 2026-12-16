using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpVisibilityNotificationTests
{
    [Fact(DisplayName = "[SEC][UC-042][APIL-104 AC5] a registry mutation that adds a protected tool still writes the "
                        + "list_changed notification with no tool name in it")]
    public async Task A_protected_tool_is_not_named_by_the_notification()
    {
        using var rig = new ListChangedRig();
        var call = await rig.OpenAsync(id: "\"sub-9\"");

        rig.Tools.Add(McpGateRig.Entry("apil104_protected_tool", McpToolAccess.Authenticated));
        var frame = await call.Sink.NextAsync();

        Assert.Equal(
            "event: message\ndata: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/tools/list_changed\",\"params\":{"
            + "\"_meta\":{\"io.modelcontextprotocol/subscriptionId\":\"sub-9\"}}}\n\n",
            frame);
        Assert.DoesNotContain("apil104_protected_tool", frame, StringComparison.Ordinal);
        await call.CloseAsync();
    }
}
