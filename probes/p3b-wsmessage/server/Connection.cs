// APIL-228 (probe, never merge): one connection, the read-ahead loop of APIL-227. A receive stays outstanding while a
// call runs, and calls run one at a time.
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;

sealed class Connection(WebSocket socket, HttpContext context, Endpoint operation, Calls mode) : IDisposable
{
    private const int MaxMessageBytes = 4096;
    private const int Backlog = 4;

    private readonly SemaphoreSlim sends = new(1, 1);
    private readonly byte[] buffer = new byte[MaxMessageBytes + 1];

    // Fires when the peer closes or the request is aborted; the token of each message is linked to it.
    private readonly CancellationTokenSource gone =
        CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);

    private readonly IHttpContextAccessor accessor =
        context.RequestServices.GetRequiredService<IHttpContextAccessor>();

    // AC4, after a call: what the accessor holds in the loop that ran it and in the loop that receives.
    private string callLoop = "not yet";
    private string receiveLoop = "not yet";

    public async Task RunAsync()
    {
        var inbox = Channel.CreateBounded<string>(Backlog);
        var calls = CallsAsync(inbox.Reader);
        try
        {
            while (await ReadAsync() is { } message)
            {
                receiveLoop = HeldByAccessor();

                // Waiting for room would leave no receive outstanding, so a peer beyond the bound is closed instead.
                if (!inbox.Writer.TryWrite(message))
                {
                    await CloseAsync(WebSocketCloseStatus.PolicyViolation, "too many messages waiting");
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
        Operation.Abandon(context.TraceIdentifier);
    }

    private async Task CallsAsync(ChannelReader<string> inbox)
    {
        await foreach (var message in inbox.ReadAllAsync())
        {
            if (gone.IsCancellationRequested)
            {
                return;
            }

            var after = $"call-loop={callLoop} receive-loop={receiveLoop}";
            var reply = await Messages.CallAsync(context, operation, mode, message, after, gone.Token);
            callLoop = HeldByAccessor();
            await ReplyAsync(reply);
        }
    }

    private string HeldByAccessor() => accessor.HttpContext is not { } held ? "nothing"
        : ReferenceEquals(held, context) ? "connection"
        : "another";

    // One text message; null once the connection is closed, by the peer or for a message above the limit.
    private async Task<string?> ReadAsync()
    {
        var length = 0;
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(length), context.RequestAborted);
            if (part.MessageType == WebSocketMessageType.Close)
            {
                await CloseAsync(WebSocketCloseStatus.NormalClosure, "bye");
                return null;
            }

            length += part.Count;
            if (length > MaxMessageBytes)
            {
                await CloseAsync(WebSocketCloseStatus.MessageTooBig, "message too big");
                return null;
            }

            if (part.EndOfMessage)
            {
                return Encoding.UTF8.GetString(buffer, 0, length);
            }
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
