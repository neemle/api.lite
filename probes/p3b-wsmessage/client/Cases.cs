// APIL-228 (probe, never merge): the checks of AC2 to AC6. Each takes the path, so the same check runs against D6 and
// against a planted mutant of it.
using System.Net;
using System.Net.WebSockets;

static class Cases
{
    private const string Subject = "8d7f0b52-1c1e-4b7a-9f5e-000000000228";

    // AC2: two messages of one connection.
    public static async Task<string> FreshAsync(Wire wire, string path, CancellationToken token)
    {
        using var peer = await Peer.OpenAsync(wire, path, token);
        var first = await peer.AskAsync("state -", token);
        var firstScoped = Value(first, "scoped");
        var second = await peer.AskAsync($"state {firstScoped}", token);
        var seen = $"first: {first}; second: {second}";
        Expect.That(
            Value(first, "items") == "fresh" && Value(second, "items") == "fresh"
            && Value(second, "dictionary") == "new"
            && firstScoped.Length == 32 && Value(second, "scoped").Length == 32
            && Value(second, "scoped") != firstScoped
            && Value(second, "previous") == "disposed",
            "AC2: " + seen);
        return seen;
    }

    // AC3: one connection, one credential, revoked between two messages. Two controls: a new connection with the revoked
    // credential shows the revocation took effect, and another open connection shows that not everything is refused.
    public static async Task<string> RevokedAsync(Wire wire, string path, CancellationToken token)
    {
        var credential = Peer.NewCredential();
        using var peer = await Peer.OpenAsync(wire, path, token, credential);
        using var other = await Peer.OpenAsync(wire, path, token);
        var before = await peer.AskAsync("whoami", token);
        var otherBefore = await other.AskAsync("whoami", token);
        Expect.That(before == $"user {Subject}" && otherBefore == before,
            $"AC3: before revocation: {before}, the other connection: {otherBefore}");
        await RevokeAsync(wire, credential, token);
        var after = await peer.AskAsync("whoami", token);
        var fresh = await AskNewAsync(wire, path, "whoami", credential, token);
        var otherAfter = await other.AskAsync("whoami", token);
        var seen = $"before revocation: {before}; after revocation: {after}; "
            + $"a new connection with the revoked credential: {fresh}; an unrevoked open connection: {otherAfter}";
        Expect.That(after == "refused Unauthenticated" && fresh == after && otherAfter == before, "AC3: " + seen);
        return seen;
    }

    // AC4: two connections whose calls overlap, then one more message on each.
    public static async Task<string> AccessorAsync(Wire wire, string path, CancellationToken token)
    {
        using var first = await Peer.OpenAsync(wire, path, token);
        using var second = await Peer.OpenAsync(wire, path, token);
        var gate = NewId("gate", wire);
        var during = await Task.WhenAll(
            first.AskAsync($"overlap {gate}", token), second.AskAsync($"overlap {gate}", token));
        var afterFirst = await first.AskAsync("after", token);
        var afterSecond = await second.AskAsync("after", token);
        var fork = NewId("fork", wire);
        await first.AskAsync($"fork {fork}", token);
        var forked = await first.AskAsync($"forked {fork}", token);
        var seen = $"first: {during[0]}, then {afterFirst}; second: {during[1]}, then {afterSecond}; {forked}";
        const string own = "own-before=True own-after=True";
        const string held = "call-loop=connection receive-loop=connection";
        Expect.That(during[0] == own && during[1] == own && afterFirst == held && afterSecond == held
            && forked == "a task the message forked sees nothing", "AC4: " + seen);
        return seen;
    }

    // AC5: an action writes an HTTP answer to its Response. Whatever breaks on the way is the check failing.
    public static async Task<string> ResponseAsync(Wire wire, string path, CancellationToken token)
    {
        using var peer = await Peer.OpenAsync(wire, path, token);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(8));
        var written = "no answer";
        try
        {
            written = await peer.AskAsync("write", limit.Token);
            var next = await peer.AskAsync("whoami", limit.Token);
            var seen = $"write answered '{written}', the next message '{next}', socket {peer.Socket.State}";
            Expect.That(written == "refused StageAnswered status=418 bytes=23" && next == $"user {Subject}", "AC5: " + seen);
            return seen;
        }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException or IOException
            || error is CheckFailed && !error.Message.StartsWith("AC5:", StringComparison.Ordinal))
        {
            throw new CheckFailed(
                $"AC5: write answered '{written}', then the connection broke: {error.GetType().Name}: {error.Message}");
        }
    }

    // AC6: a message that runs when the peer closes. A short one first shows the token is quiet while it is open.
    public static async Task<string> CloseAsync(Wire wire, string path, CancellationToken token)
    {
        using var peer = await Peer.OpenAsync(wire, path, token);
        var shortId = NewId("short", wire);
        await peer.AskAsync($"slow 100 {shortId}", token);
        var quiet = await peer.AskAsync($"outcome {shortId}", token);
        Expect.That(quiet == "completed", $"AC6: with the connection open the action outcome is '{quiet}'");

        // The control is as long and started first, on a connection that stays open: a token that fires by itself
        // cancels it too.
        using var open = await Peer.OpenAsync(wire, path, token);
        var control = NewId("open", wire);
        await open.SendAsync($"slow 8000 {control}", token);
        await RunningAsync(wire, path, control, token);
        var id = NewId("close", wire);
        await peer.SendAsync($"slow 8000 {id}", token);
        await RunningAsync(wire, path, id, token);
        await peer.Socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "enough", token);
        var outcome = await OutcomeAsync(wire, path, id, "running", token);
        Expect.That(outcome == "cancelled", $"AC6: after the close the action outcome '{outcome}'");
        var meanwhile = await OutcomeAsync(wire, path, control, "none", token);
        Expect.That(meanwhile == "running", $"AC6: the action of the open connection is '{meanwhile}'");
        return $"connection closed during an 8 s action, its token fired: {outcome}, "
            + $"the same action on an open connection is still {meanwhile}";
    }

    // AC6: the same without a close frame.
    public static async Task<string> AbortAsync(Wire wire, string path, CancellationToken token)
    {
        using var peer = await Peer.OpenAsync(wire, path, token);
        var id = NewId("abort", wire);
        await peer.SendAsync($"slow 8000 {id}", token);
        await RunningAsync(wire, path, id, token);
        peer.Socket.Abort();
        var outcome = await OutcomeAsync(wire, path, id, "running", token);
        Expect.That(outcome == "cancelled", $"AC6: after the abort the action outcome '{outcome}'");
        return $"client aborted without a close frame, the action's token fired: {outcome}";
    }

    public static Task<string> AskOnceAsync(Wire wire, string path, string message, CancellationToken token) =>
        AskNewAsync(wire, path, message, Peer.NewCredential(), token);

    // What one message changes, as the next one of the same connection sees it.
    public static async Task<string> TwoAsync(Wire wire, string path, string change, string read, CancellationToken token)
    {
        using var peer = await Peer.OpenAsync(wire, path, token);
        var changed = await peer.AskAsync(change, token);
        var next = await peer.AskAsync(read, token);
        return $"'{change}' answered '{changed}'; '{read}' in the next message answered '{next}'";
    }

    private static async Task<string> AskNewAsync(Wire wire, string path, string message, string credential,
        CancellationToken token)
    {
        using var peer = await Peer.OpenAsync(wire, path, token, credential);
        return await peer.AskAsync(message, token);
    }

    public static async Task<string> RegisterDisposeAsync(Wire wire, string path, CancellationToken token)
    {
        using var peer = await Peer.OpenAsync(wire, path, token);
        var id = NewId("held", wire);
        var registered = await peer.AskAsync($"register-dispose {id}", token);
        var later = await peer.AskAsync($"disposed {id}", token);
        return $"Response.RegisterForDisposeAsync in a message: {registered}; at the next message: {later}";
    }

    public static async Task<string> MessageAbortAsync(Wire wire, string path, CancellationToken token)
    {
        using var peer = await Peer.OpenAsync(wire, path, token);
        var aborted = await peer.AskAsync("abort", token);
        var next = await peer.AskAsync("whoami", token);
        return $"context.Abort() in a message: {aborted}; the next message: {next}";
    }

    private static async Task RevokeAsync(Wire wire, string credential, CancellationToken token)
    {
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, wire.Page("/revoke"))
        {
            Version = wire.Http2 ? HttpVersion.Version20 : HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
        request.Headers.Add("x-revoke", credential);
        using var response = await http.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
    }

    private static string NewId(string what, Wire wire) => $"{what}-{wire.Name}-{Guid.NewGuid():N}";

    private static string Value(string reply, string name) =>
        reply.Split(' ').FirstOrDefault(word => word.StartsWith(name + "=", StringComparison.Ordinal))
            is { } word ? word[(name.Length + 1)..] : "";

    // The action is seen running, so a later outcome is the outcome of this call.
    private static async Task RunningAsync(Wire wire, string path, string id, CancellationToken token)
    {
        var outcome = await OutcomeAsync(wire, path, id, "none", token);
        Expect.That(outcome == "running", $"AC6: action outcome '{outcome}' before the step under test");
    }

    // The action's outcome on a new connection, once it is no longer `while`, or after 3 s.
    private static async Task<string> OutcomeAsync(Wire wire, string path, string id, string @while,
        CancellationToken token)
    {
        using var peer = await Peer.OpenAsync(wire, path, token);
        var outcome = await peer.AskAsync($"outcome {id}", token);
        for (var attempt = 0; attempt < 30 && outcome == @while; attempt++)
        {
            await Task.Delay(100, token);
            outcome = await peer.AskAsync($"outcome {id}", token);
        }

        return outcome;
    }
}
