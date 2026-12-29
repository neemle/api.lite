// APIL-228 (probe, never merge): the endpoint of APIL-227, a small pipeline of its own that calls UseWebSockets.
static class Transport
{
    public const string SubProtocol = "apilite.jsonrpc.v1";

    public static void Map(IEndpointRouteBuilder endpoints, string path, Calls calls)
    {
        var pipeline = endpoints.CreateApplicationBuilder();
        pipeline.UseWebSockets();
        pipeline.Run(context => AcceptAsync(context, calls));
        endpoints.Map(path, pipeline.Build());
    }

    private static async Task AcceptAsync(HttpContext context, Calls calls)
    {
        var sockets = context.WebSockets;
        if (!sockets.IsWebSocketRequest || !sockets.WebSocketRequestedProtocols.Contains(SubProtocol))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        // Seen by a call only if it gets the connection's Items.
        context.Items[Operation.ConnectionMark] = true;
        var operation = context.RequestServices.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Single(endpoint => endpoint.RoutePattern.RawText == Operation.Path);

        using var socket = await sockets.AcceptWebSocketAsync(SubProtocol);
        using var connection = new Connection(socket, context, operation, calls);
        await connection.RunAsync();
    }
}
