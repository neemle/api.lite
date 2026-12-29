// APIL-227 (probe, never merge): what goes wrong without the read-ahead, so AC5's passes are known to measure it.
using System.Diagnostics;
using System.Net.WebSockets;

static class Controls
{
    public static Task NaivePingAsync(Wire wire) => Expect.CaseAsync($"control-naive-loop-no-pong-{wire.Name}", async token =>
    {
        using var peer = await Peer.OpenAsync(wire, "/ws-naive", token, pings: true);
        return await AbortedAsync(peer, $"naive-{wire.Name}", 0, token);
    });

    // The bound of the read-ahead: once the client has sent more than the queue holds, the receive stops again.
    public static Task BacklogAsync(Wire wire) => Expect.CaseAsync($"control-full-backlog-no-pong-{wire.Name}", async token =>
    {
        using var peer = await Peer.OpenAsync(wire, "/ws", token, pings: true);
        return await AbortedAsync(peer, $"backlog-{wire.Name}", 8, token);
    });

    public static Task NaiveCloseAsync(Wire wire) => Expect.CaseAsync($"control-naive-loop-close-late-{wire.Name}", async token =>
    {
        var id = $"naive-close-{wire.Name}";
        using var peer = await Peer.OpenAsync(wire, "/ws-naive", token);
        await peer.SendAsync($"slow 8000 {id}", token);
        await Task.Delay(500, token);
        await peer.Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "enough", token);
        var reply = peer.ReceiveAsync(token);
        var answered = await Task.WhenAny(reply, Task.Delay(3000, token)) == reply;
        var outcome = await Cases.OutcomeAsync(wire, id, "none", token);
        Expect.That(!answered && outcome == "running", $"close answered: {answered}, action '{outcome}'");
        return $"3 s after the close frame: no answer, action still {outcome} with its token not fired";
    });

    private static async Task<string> AbortedAsync(Peer peer, string id, int more, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            await peer.SendAsync($"slow 6000 {id}", token);
            for (var index = 0; index < more; index++)
            {
                await peer.SendAsync($"echo {index}", token);
            }

            var reply = await peer.ReceiveAsync(token);
            throw new InvalidDataException($"'{reply.Text}' arrived after {watch.Elapsed.TotalSeconds:F1} s");
        }
        catch (Exception error) when (error is not InvalidDataException && !token.IsCancellationRequested)
        {
            var took = watch.Elapsed.TotalSeconds;
            Expect.That(took < 5.5, $"{error.GetType().Name} only after {took:F1} s");
            return $"client aborted after {took:F1} s for want of a PONG ({error.GetType().Name})";
        }
    }
}
