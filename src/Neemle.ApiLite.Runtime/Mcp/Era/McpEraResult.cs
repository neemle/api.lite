using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal interface IMcpStreamBody
{
    Task WriteAsync(HttpContext context);
}

internal static class McpEraResult
{
    internal static IResult Json(int status, string body) => Results.Text(body, "application/json", statusCode: status);

    internal static IResult MethodNotFound(string id, string? method) => Json(
        StatusCodes.Status404NotFound,
        McpWire.RpcError(id, McpJsonRpc.MethodNotFoundCode, $"Method not found: {method}"));

    internal static IResult Stream(IMcpStreamBody body) => new StreamResult(body);

    private sealed class StreamResult(IMcpStreamBody body) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext) => body.WriteAsync(httpContext);
    }
}
