using System.Text.Json;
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

    // A subscription needs a signed-in caller. The library refuses one without itself, none of the application's
    // checks asked, so for a type the server has the fact is handed to the declared denial audit before the answer.
    internal static async Task<IResult> UnauthenticatedAsync(McpModernCall call, string name, JsonElement arguments)
    {
        var services = call.Http.RequestServices;
        if (McpEventsAccess.Find(services, name) is { } type)
            await McpEventsAccess.HandOverAsync(new McpToolInvocation(
                type.Name, services, call.Caller, call.Id, arguments, call.Http.RequestAborted));
        return McpEventsPollAnswer.Error(call.Id, McpEventsPollAnswer.Forbidden, ApiHelpers.ForbiddenText);
    }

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
