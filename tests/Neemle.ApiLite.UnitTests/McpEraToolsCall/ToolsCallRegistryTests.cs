using System.Net;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The modern tools/call over a runtime-registry tool (APIL-79): the request token of APIL-89 reaches the handler, a removed
// tool is unknown, and the registry's own gate holds with the legacy answer.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ToolsCallRegistryTests
{
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact(DisplayName = "[APIL-163] AC5 a runtime tool called on the modern path is given the request token: live while "
                        + "the request lives, cancelled when the client aborts it")]
    public async Task A_runtime_tool_is_given_the_request_token()
    {
        var entered = Signal();
        var observed = Signal();
        var cancelledOnEntry = true;
        var canBeCancelled = false;
        await using var rig = await ToolsCallRig.StartAsync(LegacyPinHost.Registration);
        rig.Registry.Add(McpWiringProbe.Runtime("rt.waits", handler: async call =>
        {
            cancelledOnEntry = call.CancellationToken.IsCancellationRequested;
            canBeCancelled = call.CancellationToken.CanBeCanceled;
            entered.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, call.CancellationToken);
            }
            catch (OperationCanceledException)
            {
                observed.TrySetResult();
            }

            return McpWire.ToolText(call.RpcId, "ended");
        }));
        using var detector = new CancellationTokenSource(ToolsCallRig.Detector);
        using var request = rig.Start(ToolsCallRig.ModernRequest(ToolsCallRig.Call(5, "rt.waits"), "rt.waits"));

        await entered.Task.WaitAsync(detector.Token);
        Assert.False(cancelledOnEntry);
        Assert.True(canBeCancelled);
        Assert.False(observed.Task.IsCompleted);
        await request.AbortAsync();
        await observed.Task.WaitAsync(detector.Token);

        await Assert.ThrowsAnyAsync<HttpRequestException>(() => request.Response);
    }

    [Fact(DisplayName = "[APIL-163] AC5 a runtime tool's answer is wrapped with resultType on the modern path and is the "
                        + "handler's own bytes on the legacy path")]
    public async Task A_runtime_tool_result_is_wrapped()
    {
        await using var rig = await ToolsCallRig.StartAsync(LegacyPinHost.Registration);
        rig.Registry.Add(McpWiringProbe.Runtime("rt.quick"));

        var modern = await rig.ModernAsync(5, "rt.quick");
        var legacy = await rig.LegacyAsync(5, "rt.quick");

        Assert.Equal(200, modern.Status);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":5,"result":{"resultType":"complete","content":[{"type":"text","text":"runtime rt.quick"}]}}""",
            modern.Body);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":5,"result":{"content":[{"type":"text","text":"runtime rt.quick"}]}}""", legacy.Body);
    }

    [Fact(DisplayName = "[APIL-163] AC1 a runtime tool whose structuredContent is nested 64 objects deep answers 200 on both "
                        + "eras and the modern answer leads with resultType")]
    public async Task A_deeply_nested_structured_result_is_wrapped_over_http()
    {
        var nested = string.Concat(Enumerable.Repeat("{\"n\":", 63)) + "{}" + new string('}', 63);
        await using var rig = await ToolsCallRig.StartAsync(LegacyPinHost.Registration);
        rig.Registry.Add(McpWiringProbe.Runtime(
            "rt.deep", handler: call => Task.FromResult(McpWire.ToolText(call.RpcId, "deep", nested))));

        var modern = await rig.ModernAsync(5, "rt.deep");
        var legacy = await rig.LegacyAsync(5, "rt.deep");

        var tail = "\"content\":[{\"type\":\"text\",\"text\":\"deep\"}],\"structuredContent\":" + nested + "}}";
        Assert.Equal(200, legacy.Status);
        Assert.Equal(200, modern.Status);
        GoldenJson.AssertByteExact("{\"jsonrpc\":\"2.0\",\"id\":5,\"result\":{" + tail, legacy.Body);
        GoldenJson.AssertByteExact("{\"jsonrpc\":\"2.0\",\"id\":5,\"result\":{\"resultType\":\"complete\"," + tail, modern.Body);
    }

    [Fact(DisplayName = "[APIL-163] AC4 a tool removed from the registry is unknown on the modern path: -32602, HTTP 200")]
    public async Task A_removed_tool_is_unknown_on_the_modern_path()
    {
        await using var rig = await ToolsCallRig.StartAsync(LegacyPinHost.Registration);
        rig.Registry.Add(McpWiringProbe.Runtime("rt.gone"));
        var before = await rig.ModernAsync(6, "rt.gone");

        rig.Registry.Remove("rt.gone");
        var modern = await rig.ModernAsync(7, "rt.gone");
        var legacy = await rig.LegacyAsync(7, "rt.gone");

        Assert.Contains("runtime rt.gone", before.Body, StringComparison.Ordinal);
        Assert.Equal(200, modern.Status);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":7,"error":{"code":-32602,"message":"Unknown tool: rt.gone"}}""", modern.Body);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":7,"error":{"code":-32601,"message":"Unknown MCP tool: rt.gone"}}""", legacy.Body);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-163] AC3 an anonymous modern call of a protected runtime tool answers the "
                        + "legacy refusal and the handler never runs")]
    public async Task An_anonymous_modern_call_of_a_protected_runtime_tool_is_refused()
    {
        var ran = 0;
        await using var rig = await ToolsCallRig.StartAsync(LegacyPinHost.Registration);
        rig.Registry.Add(McpWiringProbe.Runtime(
            "rt.closed", new McpToolSecurity(McpToolAccess.Authenticated), call =>
            {
                ran++;
                return McpWiringProbe.Answer(call, "ran");
            }));

        var modern = await rig.ModernAsync(8, "rt.closed");
        var legacy = await rig.LegacyAsync(8, "rt.closed");

        GoldenJson.AssertByteExact(ToolsCallRig.Refused(8, "Unauthorized", modern: true), modern.Body);
        GoldenJson.AssertByteExact(ToolsCallRig.Refused(8, "Unauthorized", modern: false), legacy.Body);
        Assert.Equal(0, ran);
    }
}
