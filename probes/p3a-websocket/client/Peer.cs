// APIL-227 (probe, never merge): a stock ClientWebSocket over HTTP/1.1 or over HTTP/2 without TLS.
using System.Net;
using System.Net.WebSockets;
using System.Text;

sealed record Wire(string Name, string Host, int Port, bool Http2)
{
    public Uri Socket(string path) => new($"ws://{Host}:{Port}{path}");

    public Uri Page(string path) => new($"http://{Host}:{Port}{path}");
}

sealed record Message(WebSocketMessageType Type, string Text, WebSocketCloseStatus? CloseStatus);

sealed class Peer : IDisposable
{
    public const string SubProtocol = "apilite.jsonrpc.v1";

    private readonly HttpMessageInvoker invoker = new(new SocketsHttpHandler());

    public ClientWebSocket Socket { get; } = new();

    // Status is that of the handshake response: 101 or 200 when accepted.
    public int Status => (int)Socket.HttpStatusCode;

    public static async Task<Peer> OpenAsync(Wire wire, string path, CancellationToken token,
        string? origin = null, string? offer = SubProtocol, bool pings = false)
    {
        var peer = new Peer();
        peer.Configure(wire, origin, offer, pings);
        await peer.Socket.ConnectAsync(wire.Socket(path), peer.invoker, token);
        return peer;
    }

    // The handshake status of a connection the server is expected to refuse, or to accept.
    public static async Task<int> HandshakeAsync(Wire wire, string path, CancellationToken token,
        string? origin = null, string? offer = SubProtocol)
    {
        using var peer = new Peer();
        peer.Configure(wire, origin, offer, pings: false);
        try
        {
            await peer.Socket.ConnectAsync(wire.Socket(path), peer.invoker, token);
        }
        catch (WebSocketException) when (peer.Status != 0)
        {
        }

        return peer.Status;
    }

    private void Configure(Wire wire, string? origin, string? offer, bool pings)
    {
        var options = Socket.Options;
        options.HttpVersion = wire.Http2 ? HttpVersion.Version20 : HttpVersion.Version11;
        options.HttpVersionPolicy = HttpVersionPolicy.RequestVersionExact;
        options.CollectHttpResponseDetails = true;
        if (origin is not null)
        {
            options.SetRequestHeader("Origin", origin);
        }

        if (offer is not null)
        {
            options.AddSubProtocol(offer);
        }

        // With a timeout the client sends PING and aborts the connection when no PONG arrives in time.
        if (pings)
        {
            options.KeepAliveInterval = TimeSpan.FromSeconds(1);
            options.KeepAliveTimeout = TimeSpan.FromSeconds(2);
        }
    }

    public async Task SendAsync(string text, CancellationToken token, bool last = true)
    {
        var bytes = new ReadOnlyMemory<byte>(Encoding.UTF8.GetBytes(text));
        await Socket.SendAsync(bytes, WebSocketMessageType.Text, last, token);
    }

    public async Task<Message> ReceiveAsync(CancellationToken token)
    {
        var buffer = new byte[16384];
        var length = 0;
        while (true)
        {
            var part = await Socket.ReceiveAsync(buffer.AsMemory(length), token);
            length += part.Count;
            if (part.EndOfMessage || part.MessageType == WebSocketMessageType.Close)
            {
                return new Message(part.MessageType, Encoding.UTF8.GetString(buffer, 0, length), Socket.CloseStatus);
            }
        }
    }

    public async Task<string> AskAsync(string text, CancellationToken token)
    {
        await SendAsync(text, token);
        var reply = await ReceiveAsync(token);
        Expect.That(reply.Type == WebSocketMessageType.Text, $"asked '{text}', got {reply.Type} {reply.CloseStatus}");
        return reply.Text;
    }

    public void Dispose()
    {
        Socket.Dispose();
        invoker.Dispose();
    }
}
