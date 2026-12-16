using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProgressGateTests
{
    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC1] the sink reaches a runtime handler that was asked for progress, "
                        + "never the host's gate, on every call: the call WITH a token is observed in the gate too")]
    public async Task Only_the_handler_is_given_the_sink()
    {
        List<IMcpProgress> inGate = [];
        List<IMcpProgress> inHandler = [];
        await using var rig = await ProgressRig.StartAsync();
        var security = new McpToolSecurity(McpToolAccess.Public, call =>
        {
            inGate.Add(call.Progress);
            return Task.FromResult(true);
        });
        rig.Registry.Add(McpWiringProbe.Runtime("rt.gated", security, call =>
        {
            inHandler.Add(call.Progress);
            return Task.FromResult(McpWire.ToolText(call.RpcId, "done"));
        }));

        await rig.SendAsync(ProgressRig.Call("rt.gated"));
        await rig.SendAsync(ProgressRig.Call("rt.gated", null, null));

        Assert.All(inGate, observed => Assert.Same(McpProgressNone.Instance, observed));
        Assert.Equal(2, inGate.Count);
        Assert.IsType<McpProgressSink>(inHandler[0]);
        Assert.Same(McpProgressNone.Instance, inHandler[1]);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC1] an admission stage, which runs before the handler, finds no "
                        + "progress sink anywhere in the request context")]
    public async Task An_admission_stage_finds_no_sink()
    {
        List<object?> seen = [];
        var calls = 0;
        await using var rig = await ProgressRig.StartAsync(extra: collection =>
            collection.AddSingleton<IAdmissionStage>(new ProgressStage(context =>
            {
                calls++;
                seen.AddRange(context.Items.Values);
            })));
        rig.Add("rt.work", ProgressHandlers.Silent());

        var reply = await rig.SendAsync(ProgressRig.Call("rt.work"));

        Assert.Equal(200, reply.Status);
        Assert.Equal(1, calls);
        Assert.DoesNotContain(seen, item => item is IMcpProgress);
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
