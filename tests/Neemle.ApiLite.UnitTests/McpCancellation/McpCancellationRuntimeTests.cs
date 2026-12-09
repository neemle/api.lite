using System.Net;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-89 [SEC][UC-043]: a runtime-registry handler is given a token that is cancelled when the request is aborted, on
// the real Kestrel loopback host with the controlled client abort of APIL-172.
[Trait("Layer", "Unit")]
public sealed class McpCancellationRuntimeTests
{
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact(DisplayName = "[SEC][UC-043] a runtime handler awaiting its token observes the cancellation when the client "
                        + "aborts the connection")]
    public async Task An_aborted_request_cancels_the_handlers_token()
    {
        var entered = Signal();
        var observed = Signal();
        var cancelledOnEntry = true;
        await using var rig = await CancellationRig.StartAsync(new CancellationHosts.OldOnly(new CancellationTrace()));
        rig.Registry.Add(CancellationRig.Tool("waits", async call =>
        {
            cancelledOnEntry = call.CancellationToken.IsCancellationRequested;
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
        using var detector = new CancellationTokenSource(CancellationRig.Detector);
        using var request = rig.Start("waits");

        await entered.Task.WaitAsync(detector.Token);
        Assert.False(cancelledOnEntry);
        Assert.False(observed.Task.IsCompleted);
        await request.AbortAsync();
        await observed.Task.WaitAsync(detector.Token);

        await Assert.ThrowsAnyAsync<HttpRequestException>(() => request.Response);
    }

    [Fact(DisplayName = "[APIL-89] a runtime handler of a request that is not aborted is given a token that can be "
                        + "cancelled and is not, and the answer is the handler's")]
    public async Task An_ordinary_request_gives_the_handler_a_live_token()
    {
        var seen = new List<(bool CanBeCancelled, bool Cancelled)>();
        await using var rig = await CancellationRig.StartAsync(new CancellationHosts.OldOnly(new CancellationTrace()));
        rig.Registry.Add(CancellationRig.Tool("quick", call =>
        {
            seen.Add((call.CancellationToken.CanBeCanceled, call.CancellationToken.IsCancellationRequested));
            return CancellationHosts.Text(call.RpcId, "quick ran");
        }));
        using var detector = new CancellationTokenSource(CancellationRig.Detector);
        using var request = rig.Start("quick");

        using var response = await request.Response.WaitAsync(detector.Token);
        var body = await response.Content.ReadAsStringAsync(detector.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("quick ran", body, StringComparison.Ordinal);
        Assert.Equal([(true, false)], seen);
    }

    [Fact(DisplayName = "[APIL-89] a host gate is given the same token as the handler")]
    public async Task The_gate_is_given_the_token()
    {
        var gated = new List<CancellationToken>();
        var handled = new List<CancellationToken>();
        await using var rig = await CancellationRig.StartAsync(new CancellationHosts.OldOnly(new CancellationTrace()));
        rig.Registry.Add(CancellationRig.Tool(
            "gated",
            call =>
            {
                handled.Add(call.CancellationToken);
                return CancellationHosts.Text(call.RpcId, "gated ran");
            },
            new McpToolSecurity(McpToolAccess.Public, call =>
            {
                gated.Add(call.CancellationToken);
                return Task.FromResult(true);
            })));
        using var detector = new CancellationTokenSource(CancellationRig.Detector);
        using var request = rig.Start("gated");

        using var response = await request.Response.WaitAsync(detector.Token);
        await response.Content.ReadAsStringAsync(detector.Token);

        Assert.Single(gated);
        Assert.Equal(gated, handled);
        Assert.True(gated[0].CanBeCanceled);
    }
}
