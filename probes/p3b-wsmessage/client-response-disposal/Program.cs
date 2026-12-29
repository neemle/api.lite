// Proposed by the section 803 review: APIL-228, FULL, round 1, dimension Size (F6). Source unchanged below this header.
using System.Net.WebSockets;
using System.Text;

var host = Environment.GetEnvironmentVariable("SERVER_HOST")
    ?? throw new InvalidOperationException("SERVER_HOST is missing");

using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var token = limit.Token;
using var socket = new ClientWebSocket();

socket.Options.AddSubProtocol("apilite.jsonrpc.v1");
socket.Options.SetRequestHeader(
    "Authorization", $"Bearer probe-{Guid.NewGuid():N}");

try
{
    await socket.ConnectAsync(new Uri($"ws://{host}:8080/ws"), token);

    var id = $"disposal-{Guid.NewGuid():N}";
    var registration = await AskAsync($"register-dispose {id}");

    if (registration != "registered")
    {
        return Fail($"Registration failed: '{registration}'");
    }

    var result = await AskAsync($"disposed {id}");
    if (result != "disposed")
    {
        return Fail($"Resource still undisposed at next call: '{result}'");
    }

    Console.WriteLine("PASS response-disposal");
    return 0;
}
catch (Exception error)
{
    return Fail($"{error.GetType().Name}: {error.Message}");
}

async Task<string> AskAsync(string command)
{
    await socket.SendAsync(
        Encoding.UTF8.GetBytes(command).AsMemory(),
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
    Console.Error.WriteLine($"FAIL response-disposal: {reason}");
    return 1;
}
