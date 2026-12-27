using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal static class McpStreamRequestId
{
    internal const int MaxLength = 256;

    internal static IResult? Refusal(McpModernCall call)
    {
        if (!McpSseAccept.Allows(call.Http.Request.Headers.Accept))
            return ApiHelpers.Error(StatusCodes.Status406NotAcceptable, McpSseBody.NotAcceptableText);
        return Allows(call.Id)
            ? null
            : McpEraResult.Json(StatusCodes.Status400BadRequest, McpWire.RpcError("null", -32600, "Invalid Request"));
    }

    internal static bool Allows(string raw) =>
        raw.Length <= MaxLength && (raw[0] is '"' or '-' || char.IsAsciiDigit(raw[0]));
}
