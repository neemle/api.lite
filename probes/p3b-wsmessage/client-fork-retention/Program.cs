// Proposed by the section 803 review: APIL-228, FULL, round 2, dimension Size (G2). Source unchanged below this header.
using System.Net.WebSockets;
using System.Text;

const string name = "fork-retention";

try
{
    var host = Environment.GetEnvironmentVariable("SERVER_HOST")
        ?? throw new InvalidOperationException("SERVER_HOST is missing");

    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    var token = deadline.Token;

    using var observer = await OpenAsync(host, token);

    var missing = await AskAsync(
        observer, $"forked {Guid.NewGuid():N}", token);

    if (missing != "refused Internal")
    {
        throw new InvalidOperationException(
            $"Unexpected missing-ID control: {missing}");
    }

    var live = Guid.NewGuid().ToString("N");

    if (await AskAsync(observer, $"fork {live}", token) != "forked")
    {
        throw new InvalidOperationException("Live fork registration failed");
    }

    var liveResult = await AskAsync(observer, $"forked {live}", token);

    if (liveResult != "a task the message forked sees nothing")
    {
        throw new InvalidOperationException(
            $"Live fork control failed: {liveResult}");
    }

    var abandoned = Guid.NewGuid().ToString("N");

    using (var owner = await OpenAsync(host, token))
    {
        var registered = await AskAsync(owner, $"fork {abandoned}", token);

        if (registered != "forked")
        {
            throw new InvalidOperationException(
                $"Fork registration failed: {registered}");
        }

        await owner.CloseAsync(
            WebSocketCloseStatus.NormalClosure, "done", token);
    }

    // Allow the server to finish its connection teardown.
    await Task.Delay(1000, token);

    var result = await AskAsync(observer, $"forked {abandoned}", token);

    if (result.StartsWith(
        "a task the message forked sees ", StringComparison.Ordinal))
    {
        throw new InvalidOperationException(
            "A disconnected owner's pending fork remained reachable " +
            $"and executable from another connection: {result}");
    }

    if (result != missing)
    {
        throw new InvalidOperationException(
            $"Unexpected abandoned-ID result: {result}");
    }

    Console.WriteLine($"PASS {name}");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"FAIL {name}: {error.Message}");
    return 1;
}

static async Task<ClientWebSocket> OpenAsync(
    string host, CancellationToken token)
{
    var socket = new ClientWebSocket();

    try
    {
        socket.Options.AddSubProtocol("apilite.jsonrpc.v1");
        socket.Options.SetRequestHeader(
            "Authorization", $"Bearer probe-{Guid.NewGuid():N}");
        socket.Options.Proxy = null;

        await socket.ConnectAsync(new Uri($"ws://{host}:8080/ws"), token);
        return socket;
    }
    catch
    {
        socket.Dispose();
        throw;
    }
}

static async Task<string> AskAsync(
    ClientWebSocket socket, string command, CancellationToken token)
{
    await socket.SendAsync(
        Encoding.UTF8.GetBytes(command).AsMemory(),
        WebSocketMessageType.Text, true, token);

    var buffer = new byte[4096];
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
