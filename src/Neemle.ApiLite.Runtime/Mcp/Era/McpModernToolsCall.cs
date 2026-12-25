using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// The modern tools/call (UC-041 S2, S5): the call routine the legacy path runs, with the one difference the era makes: an
// unknown tool is -32602 'Unknown tool' (HTTP 200, no status is named for it), and a result carries resultType.
internal static class McpModernToolsCall
{
    internal const string ResultType = "resultType";

    internal const string Complete = "complete";

    internal static readonly McpHost.UnknownTool UnknownTool = new(-32602, "Unknown tool");

    internal static async Task<IResult> HandleAsync(McpModernCall call) =>
        McpProgressCall.Token(call) is { } token
            ? await McpProgressCall.ServeAsync(call, token)
            : Result(await AnswerAsync(call));

    // Everything is read from call.Root before the task completes (the router disposes the request document after it):
    // the answer is a string, and the IResult is built from it alone.
    internal static Task<string> AnswerAsync(McpModernCall call)
    {
        if (McpJsonRpc.RepeatedEnvelope(call.Method, call.Root, call.Id) is { } twice) return Task.FromResult(twice);
        var services = call.Http.RequestServices;
        var host = services.GetRequiredService<McpBaseCatalogue>().Create(services);
        return host.Call(call.Root, call.Id, call.Caller, services, UnknownTool);
    }

    internal static IResult Result(string answer) =>
        answer.Length == 0 ? Results.Empty : McpEraResult.Json(StatusCodes.Status200OK, WithResultType(answer));

    // The answer with resultType first in its result object. The answer is spliced, not rewritten: every other byte is
    // as it was written. An error envelope, an answer that is no object with a result object, an answer that is not
    // JSON, and a result that already names resultType are returned as they are.
    internal static string WithResultType(string answer)
    {
        var bytes = Encoding.UTF8.GetBytes(answer);
        try
        {
            if (InsertionPoint(bytes) is not var (at, hasMembers)) return answer;
            var field = "\"" + ResultType + "\":\"" + Complete + "\"" + (hasMembers ? "," : "");
            return Encoding.UTF8.GetString(bytes, 0, at) + field + Encoding.UTF8.GetString(bytes, at, bytes.Length - at);
        }
        catch (JsonException)
        {
            return answer;
        }
    }

    // Where the first member of the top-level result object would start, or null when there is no such object or it
    // already names resultType.
    private static (int At, bool HasMembers)? InsertionPoint(byte[] bytes)
    {
        // The answer is the library's own and valid; a result the legacy path serves at any depth is led here too, so the
        // reader's default depth limit (64) must not apply.
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = int.MaxValue });
        reader.Read();
        if (reader.TokenType != JsonTokenType.StartObject) return null;
        for (reader.Read(); reader.TokenType == JsonTokenType.PropertyName; reader.Read())
        {
            var isResult = reader.ValueTextEquals("result"u8);
            reader.Read();
            if (!isResult)
            {
                reader.Skip();
                continue;
            }

            if (reader.TokenType != JsonTokenType.StartObject) return null;
            var at = (int)reader.TokenStartIndex + 1;
            var hasMembers = false;
            for (reader.Read(); reader.TokenType == JsonTokenType.PropertyName; reader.Read())
            {
                if (reader.ValueTextEquals("resultType"u8)) return null;
                hasMembers = true;
                reader.Read();
                reader.Skip();
            }

            return (at, hasMembers);
        }

        return null;
    }
}
