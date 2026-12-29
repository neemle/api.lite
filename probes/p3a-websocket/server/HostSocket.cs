// APIL-227 (probe, never merge): the host's own socket path, written the way a host writes one, with no subprotocol.
using System.Net.WebSockets;
using System.Text;

static class HostSocket
{
    public static async Task ServeAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var buffer = new byte[256];
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(), context.RequestAborted);
            if (part.MessageType == WebSocketMessageType.Close)
            {
                break;
            }

            var reply = new ReadOnlyMemory<byte>(
                Encoding.UTF8.GetBytes("host:" + Encoding.UTF8.GetString(buffer, 0, part.Count)));
            await socket.SendAsync(reply, WebSocketMessageType.Text, true, context.RequestAborted);
        }

        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, context.RequestAborted);
    }
}
