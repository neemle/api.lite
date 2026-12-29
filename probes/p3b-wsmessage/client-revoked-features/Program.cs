// Proposed by the section 803 review: APIL-228, FULL, round 2, dimension Security (G1). Source unchanged below this
// header.
using System.Net.WebSockets;
using System.Text;

const string name = "revoked-features";

try
{
    var host = Environment.GetEnvironmentVariable("SERVER_HOST")
        ?? throw new InvalidOperationException("SERVER_HOST is missing");

    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    var token = deadline.Token;
    var credential = $"probe-{Guid.NewGuid():N}";

    using var socket = new ClientWebSocket();
    socket.Options.AddSubProtocol("apilite.jsonrpc.v1");
    socket.Options.SetRequestHeader("Authorization", $"Bearer {credential}");
    socket.Options.Proxy = null;

    await socket.ConnectAsync(new Uri($"ws://{host}:8080/ws"), token);

    var before = await AskAsync(socket, "whoami", token);
    if (before != "user 8d7f0b52-1c1e-4b7a-9f5e-000000000228")
    {
        throw new InvalidOperationException(
            $"Initial authentication failed: {before}");
    }

    using var http = new HttpClient(new SocketsHttpHandler
    {
        UseProxy = false
    });

    using var request = new HttpRequestMessage(
        HttpMethod.Get, $"http://{host}:8080/revoke");
    request.Headers.Add("x-revoke", credential);

    using var response = await http.SendAsync(request, token);
    response.EnsureSuccessStatusCode();

    var second = await AskAsync(socket, "features", token);
    var control = await AskAsync(socket, "whoami", token);

    if (control != "refused Unauthenticated")
    {
        throw new InvalidOperationException(
            $"Revocation control failed: {control}");
    }

    if (second != "refused Unauthenticated")
    {
        throw new InvalidOperationException(
            $"Revoked second message returned '{second}'. " +
            $"Authentication control returned '{control}'.");
    }

    Console.WriteLine($"PASS {name}");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"FAIL {name}: {error.Message}");
    return 1;
}

static async Task<string> AskAsync(
    ClientWebSocket socket, string command, CancellationToken token)
{
    await socket.SendAsync(
        Encoding.UTF8.GetBytes(command).AsMemory(),
        WebSocketMessageType.Text, true, token);

    var buffer = new byte[16384];
    var length = 0;

    while (length < buffer.Length)
    {
        var part = await socket.ReceiveAsync(buffer.AsMemory(length), token);

        if (part.MessageType != WebSocketMessageType.Text)
        {
            throw new InvalidOperationException(
                $"Unexpected frame: {part.MessageType}");
        }

        length += part.Count;

        if (part.EndOfMessage)
        {
            return Encoding.UTF8.GetString(buffer, 0, length);
        }
    }

    throw new InvalidOperationException("Response exceeds test buffer");
}
