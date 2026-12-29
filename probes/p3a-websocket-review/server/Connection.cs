// APIL-227 (probe, never merge): one connection. ReadAheadAsync keeps a receive outstanding while an action runs;
// OneAtATimeAsync is the control that does not.
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;

sealed class Connection(WebSocket socket, HttpContext context) : IDisposable
{
    private const int MaxMessageBytes = 4096;
    private const int Backlog = 4;

    private readonly SemaphoreSlim sends = new(1, 1);
    private readonly byte[] buffer = new byte[MaxMessageBytes + 1];

    // The token of every action of this connection: it fires when the peer closes or the request is aborted.
    private readonly CancellationTokenSource gone =
        CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);

    public async Task ReadAheadAsync()
    {
        var inbox = Channel.CreateBounded<string>(Backlog);
        var calls = CallsAsync(inbox.Reader);
        try
        {
            while (await ReadAsync() is { } message)
            {
                // Waiting for room would leave no receive outstanding, so a peer beyond the bound is closed instead.
                if (!inbox.Writer.TryWrite(message))
                {
                    await RefuseAsync(WebSocketCloseStatus.PolicyViolation, "too many messages waiting");
                    break;
                }
            }
        }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException or IOException)
        {
            Console.WriteLine($"probe: {context.Request.Protocol} connection lost: {error.GetType().Name}");
        }
        finally
        {
            await gone.CancelAsync();
            inbox.Writer.Complete();
        }

        await calls;
    }

    public async Task OneAtATimeAsync()
    {
        while (await ReadAsync() is { } message)
        {
            await ReplyAsync(await Actions.RunAsync(message, context, gone.Token));
        }
    }

    private async Task CallsAsync(ChannelReader<string> inbox)
    {
        await foreach (var message in inbox.ReadAllAsync())
        {
            if (gone.IsCancellationRequested)
            {
                return;
            }

            await ReplyAsync(await Actions.RunAsync(message, context, gone.Token));
        }
    }

    // One text message; null once the connection is closed, by the peer or for a refused message.
    private async Task<string?> ReadAsync()
    {
        var length = 0;
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(length), context.RequestAborted);
            if (part.MessageType == WebSocketMessageType.Close)
            {
                Console.WriteLine($"probe: {context.Request.Protocol} close received");
                await CloseAsync(WebSocketCloseStatus.NormalClosure, "bye");
                return null;
            }

            length += part.Count;
            if (length > MaxMessageBytes)
            {
                await RefuseAsync(WebSocketCloseStatus.MessageTooBig, "message too big");
                return null;
            }

            if (part.EndOfMessage)
            {
                return Encoding.UTF8.GetString(buffer, 0, length);
            }
        }
    }

    // Reads what the peer still sends until its close frame, so the refusal is not lost to a reset.
    private async Task RefuseAsync(WebSocketCloseStatus status, string reason)
    {
        Console.WriteLine($"probe: {context.Request.Protocol} {reason}, close {(int)status}");
        await CloseAsync(status, reason);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (socket.State == WebSocketState.CloseSent)
        {
            await socket.ReceiveAsync(buffer.AsMemory(), limit.Token);
        }
    }

    private async Task CloseAsync(WebSocketCloseStatus status, string reason)
    {
        await gone.CancelAsync();
        await sends.WaitAsync();
        try
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                await socket.CloseOutputAsync(status, reason, context.RequestAborted);
            }
        }
        finally
        {
            sends.Release();
        }
    }

    private async Task ReplyAsync(string reply)
    {
        await sends.WaitAsync();
        try
        {
            if (socket.State == WebSocketState.Open && !gone.IsCancellationRequested)
            {
                var bytes = new ReadOnlyMemory<byte>(Encoding.UTF8.GetBytes(reply));
                await socket.SendAsync(bytes, WebSocketMessageType.Text, true, context.RequestAborted);
            }
        }
        finally
        {
            sends.Release();
        }
    }

    public void Dispose()
    {
        gone.Dispose();
        sends.Dispose();
    }
}
