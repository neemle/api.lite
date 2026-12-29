// APIL-227 (probe, never merge): the shape under test, D6 first half. The mapped endpoint is a small pipeline of its
// own that calls UseWebSockets itself and takes any method (HTTP/2 arrives as CONNECT).
static class Transport
{
    public const string SubProtocol = "apilite.jsonrpc.v1";

    public static void Map(IEndpointRouteBuilder endpoints, string path, Func<Connection, Task> session,
        bool middleware = true)
    {
        var pipeline = endpoints.CreateApplicationBuilder();
        if (middleware)
        {
            pipeline.UseWebSockets();
        }

        pipeline.Run(context => AcceptAsync(context, session));
        endpoints.Map(path, pipeline.Build());
    }

    private static async Task AcceptAsync(HttpContext context, Func<Connection, Task> session)
    {
        var sockets = context.WebSockets;
        if (!sockets.IsWebSocketRequest)
        {
            await RefuseAsync(context, "not a WebSocket request");
            return;
        }

        if (!sockets.WebSocketRequestedProtocols.Contains(SubProtocol))
        {
            await RefuseAsync(context, "no subprotocol this path serves");
            return;
        }

        using var socket = await sockets.AcceptWebSocketAsync(SubProtocol);
        using var connection = new Connection(socket, context);
        await session(connection);
    }

    private static async Task RefuseAsync(HttpContext context, string reason)
    {
        Console.WriteLine($"probe: {context.Request.Protocol} {context.Request.Method} {context.Request.Path}: 400 {reason}");
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsync(reason);
    }
}
