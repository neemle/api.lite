// APIL-228 (probe, never merge): a stock ClientWebSocket over HTTP/1.1 or over HTTP/2 without TLS, with a bearer token on
// the handshake.
using System.Net;
using System.Net.WebSockets;
using System.Text;

sealed record Wire(string Name, string Host, int Port, bool Http2)
{
    public Uri Socket(string path) => new($"ws://{Host}:{Port}{path}");

    public Uri Page(string path) => new($"http://{Host}:{Port}{path}");
}

sealed class Peer : IDisposable
{
    private const string SubProtocol = "apilite.jsonrpc.v1";

    private readonly HttpMessageInvoker invoker = new(new SocketsHttpHandler());

    public ClientWebSocket Socket { get; } = new();

    public static string NewCredential() => $"probe-{Guid.NewGuid():N}";

    public static async Task<Peer> OpenAsync(Wire wire, string path, CancellationToken token, string? credential = null)
    {
        var peer = new Peer();
        var options = peer.Socket.Options;
        options.HttpVersion = wire.Http2 ? HttpVersion.Version20 : HttpVersion.Version11;
        options.HttpVersionPolicy = HttpVersionPolicy.RequestVersionExact;
        options.AddSubProtocol(SubProtocol);
        options.SetRequestHeader("Authorization", "Bearer " + (credential ?? NewCredential()));
        await peer.Socket.ConnectAsync(wire.Socket(path), peer.invoker, token);
        return peer;
    }

    public async Task SendAsync(string text, CancellationToken token)
    {
        var bytes = new ReadOnlyMemory<byte>(Encoding.UTF8.GetBytes(text));
        await Socket.SendAsync(bytes, WebSocketMessageType.Text, true, token);
    }

    public async Task<string> AskAsync(string text, CancellationToken token)
    {
        await SendAsync(text, token);
        var buffer = new byte[16384];
        var length = 0;
        while (true)
        {
            var part = await Socket.ReceiveAsync(buffer.AsMemory(length), token);
            Expect.That(part.MessageType == WebSocketMessageType.Text,
                $"asked '{text}', got {part.MessageType} {Socket.CloseStatus}");
            length += part.Count;
            if (part.EndOfMessage)
            {
                return Encoding.UTF8.GetString(buffer, 0, length);
            }
        }
    }

    public void Dispose()
    {
        Socket.Dispose();
        invoker.Dispose();
    }
}
