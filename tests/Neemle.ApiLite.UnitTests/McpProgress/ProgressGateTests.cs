using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProgressGateTests
{
    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC1] the sink reaches a runtime handler that was asked for progress, "
                        + "never the host's gate, and a handler that was not asked has the inert one")]
    public async Task Only_the_handler_is_given_the_sink()
    {
        IMcpProgress? inGate = null;
        List<IMcpProgress> inHandler = [];
        await using var rig = await ProgressRig.StartAsync();
        var security = new McpToolSecurity(McpToolAccess.Public, call =>
        {
            inGate = call.Progress;
            return Task.FromResult(true);
        });
        rig.Registry.Add(McpWiringProbe.Runtime("rt.gated", security, call =>
        {
            inHandler.Add(call.Progress);
            return Task.FromResult(McpWire.ToolText(call.RpcId, "done"));
        }));

        await rig.SendAsync(ProgressRig.Call("rt.gated"));
        await rig.SendAsync(ProgressRig.Call("rt.gated", null, null));

        Assert.Same(McpProgressNone.Instance, inGate);
        Assert.IsType<McpProgressSink>(inHandler[0]);
        Assert.Same(McpProgressNone.Instance, inHandler[1]);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC2] a refused call (anonymous caller, tool needs a user) with a "
                        + "token and an event-stream Accept is the ordinary JSON refusal and never runs the handler")]
    public async Task A_refused_call_is_json_and_does_not_run_the_handler()
    {
        var ran = false;
        await using var rig = await ProgressRig.StartAsync();
        rig.Registry.Add(McpWiringProbe.Runtime("rt.private", new McpToolSecurity(McpToolAccess.Authenticated), call =>
        {
            ran = true;
            return Task.FromResult(McpWire.ToolText(call.RpcId, "done"));
        }));

        var reply = await rig.SendAsync(ProgressRig.Call("rt.private"));
        await rig.EndedAsync();

        Assert.StartsWith("application/json", reply.ContentType, StringComparison.Ordinal);
        Assert.False(ran);
        Assert.Equal(0, rig.Budget.Taken);
    }
}
