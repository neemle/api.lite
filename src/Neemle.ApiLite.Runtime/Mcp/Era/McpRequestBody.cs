using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal sealed class McpRequestBody(HttpContext context)
{
    private Task<byte[]?>? read;

    internal Task<byte[]?> ReadAsync() =>
        read ??= RequestBody.ReadUtf8Async(context.Request.Body, context.RequestAborted);
}
