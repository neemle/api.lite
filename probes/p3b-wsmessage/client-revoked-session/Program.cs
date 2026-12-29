// Proposed by the section 803 review: APIL-228, FULL, round 1, dimension Security (F1, F2). Source unchanged below this
// header. HELD (rule 803.8): it passes only with a change of D6 of the Architecture Decision on APIL-144; the redesign is
// owed there and on APIL-232, and the routing record is the APIL-228 verdict comment on APIL-144.
using System.Net.WebSockets;
using System.Text;

var host = Environment.GetEnvironmentVariable("SERVER_HOST")
    ?? throw new InvalidOperationException("SERVER_HOST is missing");

using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
var token = limit.Token;
var credential = $"probe-{Guid.NewGuid():N}";
var control = $"probe-{Guid.NewGuid():N}";
const string subject = "user 8d7f0b52-1c1e-4b7a-9f5e-000000000228";
const string denied = "refused Unauthenticated";

try
{
    using var existing = await OpenAsync(credential);
    using var unaffected = await OpenAsync(control);

    if (await AskAsync(existing) != subject ||
        await AskAsync(unaffected) != subject)
    {
        return Fail("Initial authentication failed");
    }

    using var http = new HttpClient(
        new SocketsHttpHandler { UseProxy = false });
    using var request = new HttpRequestMessage(
        HttpMethod.Get, $"http://{host}:8084/revoke");
    request.Headers.Add("x-revoke", credential);
    using var response = await http.SendAsync(request, token);
    response.EnsureSuccessStatusCode();

    using var fresh = await OpenAsync(credential);
    var freshResult = await AskAsync(fresh);
    var controlResult = await AskAsync(unaffected);

    if (freshResult != denied)
    {
        return Fail($"Revocation control failed, got '{freshResult}'");
    }

    if (controlResult != subject)
    {
        return Fail($"Unrevoked control failed, got '{controlResult}'");
    }

    var result = await AskAsync(existing);
    if (result != denied)
    {
        return Fail($"Established session accepted revoked identity: '{result}'");
    }

    Console.WriteLine("PASS revoked-session");
    return 0;
}
catch (Exception error)
{
    return Fail($"{error.GetType().Name}: {error.Message}");
}

async Task<ClientWebSocket> OpenAsync(string value)
{
    var socket = new ClientWebSocket();
    try
    {
        socket.Options.AddSubProtocol("apilite.jsonrpc.v1");
        socket.Options.SetRequestHeader("Authorization", "Bearer " + value);
        await socket.ConnectAsync(new Uri($"ws://{host}:8084/ws"), token);
        return socket;
    }
    catch
    {
        socket.Dispose();
        throw;
    }
}

async Task<string> AskAsync(ClientWebSocket socket)
{
    await socket.SendAsync(
        Encoding.UTF8.GetBytes("whoami").AsMemory(),
        WebSocketMessageType.Text, true, token);

    var buffer = new byte[1024];
    var length = 0;
    while (length < buffer.Length)
    {
        var part = await socket.ReceiveAsync(buffer.AsMemory(length), token);
        if (part.MessageType != WebSocketMessageType.Text)
        {
            throw new InvalidOperationException("Expected a text answer");
        }

        length += part.Count;
        if (part.EndOfMessage)
        {
            return Encoding.UTF8.GetString(buffer, 0, length);
        }
    }

    throw new InvalidOperationException("Oversized answer");
}

static int Fail(string reason)
{
    Console.Error.WriteLine($"FAIL revoked-session: {reason}");
    return 1;
}
