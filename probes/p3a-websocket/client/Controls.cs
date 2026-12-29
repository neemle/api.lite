// APIL-227 (probe, never merge): what goes wrong without the read-ahead, so AC5's passes are known to measure it.
using System.Diagnostics;
using System.Net.WebSockets;

static class Controls
{
    public static Task NaivePingAsync(Wire wire) => Expect.CaseAsync($"control-naive-loop-no-pong-{wire.Name}", async token =>
    {
        using var peer = await Peer.OpenAsync(wire, "/ws-naive", token, pings: true);
        return await AbortedAsync(peer, wire, token);
    });

    // The bound of the read-ahead: a peer that sends more than the queue holds is closed, not left unanswered.
    public static Task BacklogAsync(Wire wire) => Expect.CaseAsync($"full-backlog-closes-1008-{wire.Name}", async token =>
    {
        using var peer = await Peer.OpenAsync(wire, "/ws", token, pings: true);
        var id = Cases.NewId("backlog", wire);
        await peer.SendAsync($"slow 30000 {id}", token);
        await Cases.RunningAsync(wire, id, token);
        var watch = Stopwatch.StartNew();
        for (var index = 0; index < 8; index++)
        {
            await peer.SendAsync($"echo {index}", token);
        }

        var reply = await peer.ReceiveAsync(token);
        var took = watch.Elapsed.TotalSeconds;
        Expect.That(reply.CloseStatus == WebSocketCloseStatus.PolicyViolation && took < 3,
            $"{reply.Type} {reply.CloseStatus} after {took:F1} s");
        await peer.Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "seen", token);
        var outcome = await Cases.OutcomeAsync(wire, id, "running", token);
        Expect.That(outcome == "cancelled", $"action outcome '{outcome}'");
        return $"8 messages behind a running one, queue of 4: close 1008 in {took * 1000:F0} ms, action {outcome}";
    });

    public static Task NaiveCloseAsync(Wire wire) => Expect.CaseAsync($"control-naive-loop-close-late-{wire.Name}", async token =>
    {
        var id = Cases.NewId("naive-close", wire);
        using var peer = await Peer.OpenAsync(wire, "/ws-naive", token);
        await peer.SendAsync($"slow 8000 {id}", token);
        await Cases.RunningAsync(wire, id, token);
        await peer.Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "enough", token);
        var reply = peer.ReceiveAsync(token);
        var answered = await Task.WhenAny(reply, Task.Delay(3000, token)) == reply;
        var outcome = await Cases.OutcomeAsync(wire, id, "none", token);
        Expect.That(!answered && outcome == "running", $"close answered: {answered}, action '{outcome}'");
        return $"3 s after the close frame: no answer, action still {outcome} with its token not fired";
    });

    // Only a failure of the receive, after about the 3 s of ping interval and PONG timeout, with the socket aborted and
    // the server still answering, counts; a failed send or an early transport error does not.
    private static async Task<string> AbortedAsync(Peer peer, Wire wire, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        await peer.SendAsync($"slow 6000 {Cases.NewId("naive", wire)}", token);
        try
        {
            var reply = await peer.ReceiveAsync(token);
            throw new InvalidDataException($"'{reply.Text}' arrived after {watch.Elapsed.TotalSeconds:F1} s");
        }
        catch (Exception error) when (error is not InvalidDataException && !token.IsCancellationRequested)
        {
            var took = watch.Elapsed.TotalSeconds;
            var state = peer.Socket.State;
            var chain = $"{error.GetType().Name}: {error.Message} {error.InnerException?.Message}";
            Expect.That(took is > 2.5 and < 5.5 && state == WebSocketState.Aborted, $"{state} after {took:F1} s, {chain}");
            var alive = await Cases.OutcomeAsync(wire, "nothing", "", token);
            Expect.That(alive == "none", $"the server answered '{alive}'");
            return $"client socket {state} {took:F1} s after the send, server still answering ({chain})";
        }
    }
}
