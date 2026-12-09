using System.Net.Sockets;

namespace Neemle.ApiLite.Tests;

public sealed class AbortableRequest : IDisposable
{
    private readonly TaskCompletionSource<Socket> _socket = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly HttpClient _client;

    internal AbortableRequest(Uri baseAddress, HttpRequestMessage request)
    {
        _client = new HttpClient(new SocketsHttpHandler { ConnectCallback = ConnectAsync })
        {
            BaseAddress = baseAddress,
        };
        Response = _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
    }

    public Task<HttpResponseMessage> Response { get; }

    public async Task AbortAsync()
    {
        var socket = await _socket.Task;
        socket.Dispose();
    }

    public void Dispose() => _client.Dispose();

    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(context.DnsEndPoint, token);
        }
        catch (Exception failure)
        {
            socket.Dispose();
            _socket.TrySetException(failure);
            throw;
        }

        _socket.TrySetResult(socket);
        return new NetworkStream(socket, ownsSocket: true);
    }
}
