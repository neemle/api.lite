using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal static class McpWebhookAnswers
{
    internal const int CallbackEndpointError = -32027;
    internal const string CallbackEndpointText = "CallbackEndpointError";

    // Params the two methods cannot take are a bad request: HTTP 400 with the -32602 body.
    internal static async Task<IResult> RefusingAsync(McpModernCall call, Func<Task<IResult>> serve)
    {
        try
        {
            return await serve();
        }
        catch (McpEventRefusedException refused)
        {
            return McpEraResult.Json(
                StatusCodes.Status400BadRequest,
                McpWire.RpcError(call.Id, McpEventsPollAnswer.InvalidParams, refused.Message));
        }
    }

    internal static Task<IResult> Unauthenticated(string id) => Task.FromResult(
        McpEventsPollAnswer.Error(id, McpEventsPollAnswer.Forbidden, ApiHelpers.ForbiddenText));

    internal static IResult Unverified(string id, string reason) => McpEventsPollAnswer.DataError(
        id, StatusCodes.Status200OK, CallbackEndpointError, CallbackEndpointText,
        writer => writer.WriteString("reason", reason));

    internal static IResult NoSubscription(string id) => McpEventsPollAnswer.DataError(
        id, StatusCodes.Status200OK, McpEventsPollAnswer.NotFound, McpEventsPollAnswer.NotFoundText,
        writer => writer.WriteString("kind", "subscription"));

    internal static IResult Subscribed(string id, McpWebhookSubscription subscription, bool truncated) =>
        McpEraResult.Json(StatusCodes.Status200OK, McpRpcFrame.Write(id, "result", writer =>
        {
            writer.WriteString(McpModernToolsCall.ResultType, McpModernToolsCall.Complete);
            writer.WriteString("id", subscription.Id);
            if (subscription.RefreshBefore is { } before) writer.WriteString("refreshBefore", before);
            else writer.WriteNull("refreshBefore");
            writer.WriteString("cursor", subscription.Cursor);
            writer.WriteBoolean("truncated", truncated);
        }));

    internal static IResult Unsubscribed(string id) => McpEraResult.Json(
        StatusCodes.Status200OK,
        McpRpcFrame.Write(id, "result", writer =>
            writer.WriteString(McpModernToolsCall.ResultType, McpModernToolsCall.Complete)));
}
