// APIL-227 (probe, never merge): the cases of AC2 to AC6.
using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;

static class Cases
{
    private const string Allowed = "http://allowed.example";
    private const string Foreign = "http://foreign.example";

    public static Task EchoAsync(Wire wire) => Expect.CaseAsync($"echo-{wire.Name}", async token =>
    {
        using var peer = await Peer.OpenAsync(wire, "/ws", token);
        var who = await peer.AskAsync("who", token);
        Expect.That(who == (wire.Http2 ? "HTTP/2 CONNECT" : "HTTP/1.1 GET"), $"the server saw '{who}'");
        Expect.That(peer.Socket.SubProtocol == Peer.SubProtocol, $"subprotocol '{peer.Socket.SubProtocol}'");
        for (var index = 0; index < 3; index++)
        {
            var reply = await peer.AskAsync($"echo frame {index}", token);
            Expect.That(reply == $"echo frame {index}", $"echoed '{reply}'");
        }

        await peer.Socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", token);
        return $"handshake {peer.Status}, server saw {who}, subprotocol {peer.Socket.SubProtocol}, 3 frames echoed";
    });

    public static Task OriginRefusedAsync(Wire wire) => Expect.CaseAsync($"origin-refused-{wire.Name}", async token =>
    {
        var foreign = await Peer.HandshakeAsync(wire, "/ws", token, origin: Foreign);
        var seen = $"origin {Foreign}: {foreign}";
        Expect.That(foreign == 403, seen);
        return seen;
    });

    public static Task OriginAcceptedAsync(Wire wire) => Expect.CaseAsync($"origin-accepted-{wire.Name}", async token =>
    {
        var allowed = await Peer.HandshakeAsync(wire, "/ws", token, origin: Allowed);
        var none = await Peer.HandshakeAsync(wire, "/ws", token);
        var accepted = wire.Http2 ? 200 : 101;
        var seen = $"origin {Allowed}: {allowed}, no Origin: {none}";
        Expect.That(allowed == accepted && none == accepted, seen);
        return seen;
    });

    public static Task OwnOptionsAsync(Wire wire) =>
        Expect.CaseAsync($"own-options-drop-service-origins-{wire.Name}", async token =>
        {
            using var peer = await Peer.OpenAsync(wire, "/ws", token, origin: Foreign);
            var reply = await peer.AskAsync("echo in", token);
            Expect.That(reply == "echo in", $"echoed '{reply}'");
            return $"host passed UseWebSockets(options): origin {Foreign}, absent from the services' list, " +
                $"got {peer.Status} on the library path";
        });

    // AC5, ping: the client aborts after 2 s without a PONG, and the action takes 5 s.
    public static Task PingAsync(Wire wire) => Expect.CaseAsync($"ping-during-action-{wire.Name}", async token =>
    {
        using var peer = await Peer.OpenAsync(wire, "/ws", token, pings: true);
        var watch = Stopwatch.StartNew();
        var id = NewId("ping", wire);
        await peer.SendAsync($"slow 5000 {id}", token);
        await peer.SendAsync("echo second", token);
        await peer.SendAsync("echo third", token);
        var first = await peer.ReceiveAsync(token);
        var took = watch.Elapsed.TotalSeconds;
        var second = await peer.ReceiveAsync(token);
        var third = await peer.ReceiveAsync(token);
        Expect.That(first.Text == $"done {id}" && took >= 4.5, $"'{first.Text}' after {took:F1} s");
        Expect.That(second.Text == "echo second" && third.Text == "echo third", $"'{second.Text}', '{third.Text}'");
        return $"client pings every 1 s with a 2 s PONG timeout: connection open after a {took:F1} s action, " +
            "queued messages answered in order";
    });

    public static Task CloseAsync(Wire wire) => Expect.CaseAsync($"close-during-action-{wire.Name}", async token =>
    {
        var id = NewId("close", wire);
        using var peer = await Peer.OpenAsync(wire, "/ws", token);
        await peer.SendAsync($"slow 30000 {id}", token);
        await RunningAsync(wire, id, token);
        var watch = Stopwatch.StartNew();
        await peer.Socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "enough", token);
        var took = watch.Elapsed.TotalSeconds;
        Expect.That(took < 3 && peer.Socket.State == WebSocketState.Closed, $"{peer.Socket.State} after {took:F1} s");
        var outcome = await OutcomeAsync(wire, id, "running", token);
        Expect.That(outcome == "cancelled", $"action outcome '{outcome}'");
        return $"close answered in {took * 1000:F0} ms during a 30 s action, its token fired: {outcome}";
    });

    public static Task StubbornAsync(Wire wire) => Expect.CaseAsync($"close-while-token-ignored-{wire.Name}", async token =>
    {
        var id = NewId("stubborn", wire);
        using var peer = await Peer.OpenAsync(wire, "/ws", token);
        await peer.SendAsync($"stubborn 4000 {id}", token);
        await RunningAsync(wire, id, token);
        var watch = Stopwatch.StartNew();
        await peer.Socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "enough", token);
        var took = watch.Elapsed.TotalSeconds;
        var meanwhile = await OutcomeAsync(wire, id, "none", token);
        var after = await OutcomeAsync(wire, id, "running", token);
        Expect.That(took < 2 && meanwhile == "running", $"close took {took:F1} s, action '{meanwhile}'");
        Expect.That(after == "completed after the token fired", $"action outcome '{after}'");
        return $"close answered in {took * 1000:F0} ms while the action ran on, later: {after}";
    });

    public static Task AbortAsync(Wire wire) => Expect.CaseAsync($"abort-fires-token-{wire.Name}", async token =>
    {
        var id = NewId("abort", wire);
        using var peer = await Peer.OpenAsync(wire, "/ws", token);
        await peer.SendAsync($"slow 30000 {id}", token);
        await RunningAsync(wire, id, token);
        peer.Socket.Abort();
        var outcome = await OutcomeAsync(wire, id, "running", token);
        Expect.That(outcome == "cancelled", $"action outcome '{outcome}'");
        return $"client aborted without a close frame, the action's token fired: {outcome}";
    });

    public static Task HostPathAsync(Wire wire) => Expect.CaseAsync($"host-own-path-{wire.Name}", async token =>
    {
        using var peer = await Peer.OpenAsync(wire, "/host", token, offer: null);
        var reply = await peer.AskAsync("hello", token);
        Expect.That(reply == "host:hello", $"echoed '{reply}'");
        await peer.Socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", token);
        return $"the host's own socket path answered '{reply}', handshake {peer.Status}";
    });

    // Control: the same endpoint without its own UseWebSockets sees no WebSocket request.
    public static Task BareAsync(Wire wire) => Expect.CaseAsync($"control-no-middleware-{wire.Name}", async token =>
    {
        var status = await Peer.HandshakeAsync(wire, "/ws-bare", token);
        Expect.That(status == 400, $"handshake {status}");
        return $"without UseWebSockets in the endpoint the same handshake is {status}";
    });

    public static Task PlainGetAsync(Wire wire, Wire live) => Expect.CaseAsync($"plain-get-{wire.Name}", async token =>
    {
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, wire.Page("/ws"))
        {
            Version = wire.Http2 ? HttpVersion.Version20 : HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
        using var response = await http.SendAsync(request, token);
        var body = await response.Content.ReadAsStringAsync(token);
        var seen = $"GET /ws HTTP/{response.Version}: {(int)response.StatusCode} '{body}'";
        Expect.That((int)response.StatusCode == 400 && body == "not a WebSocket request", seen);
        await StillAnswersAsync(live, token);
        return seen + $", the server still answers on {live.Name}";
    });

    public static Task SubProtocolAsync(Wire wire, Wire live) => Expect.CaseAsync($"unknown-subprotocol-{wire.Name}", async token =>
    {
        var unknown = await Peer.HandshakeAsync(wire, "/ws", token, offer: "nope.v1");
        var none = await Peer.HandshakeAsync(wire, "/ws", token, offer: null);
        var seen = $"offered nope.v1: {unknown}, offered none: {none}";
        Expect.That(unknown == 400 && none == 400, seen);
        await StillAnswersAsync(live, token);
        return seen + $", the server still answers on {live.Name}";
    });

    public static Task TooBigAsync(Wire wire) => Expect.CaseAsync($"too-big-{wire.Name}", async token =>
    {
        using (var peer = await Peer.OpenAsync(wire, "/ws", token))
        {
            var atLimit = new string('a', 4096);
            Expect.That(await peer.AskAsync(atLimit, token) == atLimit, "4096 bytes were not echoed");
        }

        var one = await RefusedAsync(wire, [new string('a', 4097)], token);
        var large = await RefusedAsync(wire, [new string('a', 200_000)], token);
        var parts = await RefusedAsync(wire, [new string('a', 2000), new string('a', 2000), new string('a', 2000)], token);
        var seen = $"4096 bytes echoed; 4097: {one}; 200000: {large}; 3 fragments of 2000: {parts}";
        const string refused = "close 1009";
        Expect.That(one == refused && large == refused && parts == refused, seen);
        await StillAnswersAsync(wire, token);
        return seen + ", the server still answers";
    });

    private static async Task<string> RefusedAsync(Wire wire, string[] fragments, CancellationToken token)
    {
        using var peer = await Peer.OpenAsync(wire, "/ws", token);
        for (var index = 0; index < fragments.Length; index++)
        {
            await peer.SendAsync(fragments[index], token, last: index == fragments.Length - 1);
        }

        var reply = await peer.ReceiveAsync(token);
        if (reply.Type != WebSocketMessageType.Close)
        {
            return $"{reply.Type} of {reply.Text.Length}";
        }

        await peer.Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "seen", token);
        return $"close {(int?)reply.CloseStatus}";
    }

    private static async Task StillAnswersAsync(Wire wire, CancellationToken token)
    {
        using var peer = await Peer.OpenAsync(wire, "/ws", token);
        var reply = await peer.AskAsync("echo still here", token);
        Expect.That(reply == "echo still here", $"echoed '{reply}'");
    }

    // Observation on the exit of the server at an HTTP/1.1 handshake: the same binary, one hash, nothing else. It states
    // what one hash does in this image and passes or fails nothing, so a repaired image needs no new expectation.
    public static async Task ObserveHashAsync(Wire wire, string algorithm)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var peer = await Peer.OpenAsync(wire, "/ws", limit.Token);
        var seen = await peer.AskAsync($"crypto {algorithm}", limit.Token);
        Console.WriteLine($"OBSERVED {algorithm}: a child of the server binary computing it ended: {seen}");
    }

    public static string NewId(string what, Wire wire) => $"{what}-{wire.Name}-{Guid.NewGuid():N}";

    // The action is seen running, so a later outcome is the outcome of this call.
    public static async Task RunningAsync(Wire wire, string id, CancellationToken token)
    {
        var outcome = await OutcomeAsync(wire, id, "none", token);
        Expect.That(outcome == "running", $"action outcome '{outcome}' before the step under test");
    }

    // The action's outcome on a new connection, once it is no longer `while`.
    public static async Task<string> OutcomeAsync(Wire wire, string id, string @while, CancellationToken token)
    {
        using var peer = await Peer.OpenAsync(wire, "/ws", token);
        var outcome = await peer.AskAsync($"outcome {id}", token);
        for (var attempt = 0; attempt < 60 && outcome == @while; attempt++)
        {
            await Task.Delay(100, token);
            outcome = await peer.AskAsync($"outcome {id}", token);
        }

        return outcome;
    }
}
