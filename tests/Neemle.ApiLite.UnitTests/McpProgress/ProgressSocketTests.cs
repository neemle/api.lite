using System.Net.Sockets;
using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProgressSocketTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(8);

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 D8] over a real socket a client that sends the call and never reads "
                        + "cannot freeze the handler or hold the slot: the stalled write is cut, the call is "
                        + "cancelled, the connection is aborted and the slot is free again, all within 8 s: "
                        + "the cut is at the configured 300 ms, not at the 10 s default")]
    public async Task A_client_that_never_reads_cannot_hold_the_call()
    {
        var flood = new Flood();
        await using var rig = await ProgressRig.StartAsync(options =>
        {
            options.TimeProvider = TimeProvider.System;
            options.ProgressMinInterval = TimeSpan.Zero;
            options.ProgressWriteTimeout = TimeSpan.FromMilliseconds(300);
            options.MaxStreams = 1;
        });
        rig.Add("rt.flood", flood.Handler);
        rig.Add("rt.silent", ProgressHandlers.Silent());
        using var client = new TcpClient { ReceiveBufferSize = 1024 };
        await client.ConnectAsync(rig.BaseAddress.Host, rig.BaseAddress.Port);
        await client.GetStream().WriteAsync(Request("rt.flood"));

        await flood.Cancelled.Task.WaitAsync(Patience);
        await rig.EndedAsync();

        Assert.True(flood.Reports > 1);
        Assert.Equal(0, rig.Budget.Taken);
        Assert.Equal(200, (await rig.SendAsync(ProgressRig.Call("rt.silent"))).Status);
        await Drained(client).WaitAsync(ProgressRig.Detector);
    }

    private static byte[] Request(string tool)
    {
        var body = ModernMeta.Complete(
            "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool
            + "\",\"arguments\":{},\"_meta\":{\"progressToken\":\"tok\"}}}");
        return Encoding.UTF8.GetBytes(
            "POST /mcp HTTP/1.1\r\nHost: localhost\r\nContent-Type: application/json\r\n"
            + "Accept: text/event-stream\r\nMCP-Protocol-Version: 2026-07-28\r\nMcp-Method: tools/call\r\n"
            + "Mcp-Name: " + tool + "\r\nContent-Length: " + Encoding.UTF8.GetByteCount(body) + "\r\n\r\n" + body);
    }

    private static async Task Drained(TcpClient client)
    {
        try
        {
            await client.GetStream().CopyToAsync(Stream.Null);
        }
        catch (IOException)
        {
        }
    }

    private sealed class Flood
    {
        private static readonly string Big = new('é', McpProgressFrame.MaxMessageChars);

        private int reports;

        internal TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal int Reports => Volatile.Read(ref reports);

        internal async Task<string> Handler(McpToolInvocation call)
        {
            for (var step = 1; step < 100000 && !call.CancellationToken.IsCancellationRequested; step++)
            {
                await call.Progress.ReportAsync(step, null, Big);
                Interlocked.Increment(ref reports);
            }

            if (call.CancellationToken.IsCancellationRequested) Cancelled.TrySetResult();
            return McpWire.ToolText(call.RpcId, "done");
        }
    }
}
